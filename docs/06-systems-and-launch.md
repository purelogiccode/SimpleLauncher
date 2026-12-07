# 06 — Systems & Launch

> System model, the game-launch pipeline, launch strategies, emulator config handlers, AI parameter resolution.
> Related: [05 — Configuration](05-configuration.md) · [07 — Core Services](07-core-services.md) · [18 — Emulator Parameters](18-emulator-parameters.md)

## System model

A "system" = `ISystemManager` (see [05 — Configuration](05-configuration.md#systemxml)): name, one or more ROM folders, image folder, file formats to search/launch, extract-before-launch flag, group-by-folder flag, and 1–5 emulator configurations.

- Loaded from `system.xml` by `SystemManagerService` (via `SystemConfigurationService` in the app).
- Validated by `DisplaySystemInformation` (bad paths shown red + error dialog) and `EditSystemWindow.SaveSystem` (name/character/path validation, relative-path rewriting to `%BASEFOLDER%`, GroupByFolder restricted to MAME/DOSBox).

## Launch pipeline (`GameLauncherService`)

`SimpleLauncher\Services\GameLauncher\GameLauncherService.cs`

```mermaid
flowchart TD
    A[User clicks game] --> B[Build LaunchContext]
    B --> C[ValidateContextAsync<br/>existence, long paths, OneDrive, GroupByFolder]
    C --> D{Emulator config handler matches?}
    D -- yes --> E[HandleConfigurationAsync<br/>writes emulator config / shows window]
    E -- false --> Z[Launch vetoed]
    E -- true --> F
    D -- no --> F[Pick ILaunchStrategy by priority]
    F --> G[Execute strategy<br/>launch / extract / mount / convert]
    G --> H[Wait for exit]
    H --> I[Exit-code check<br/>+ optional AI parameter fix]
    I --> J[Record play time >5s, stats, history, GamePlayed event]
```

Key points (with citations):

- Entry point `HandleButtonClickAsync` (`:92`); guards: no system (`:117`), no emulators (`:126`), emulator lookup by name (`:136`).
- `ValidateContextAsync` (`:145`, impl `:212`): file/dir existence incl. long paths (`:225-231`), Unicode-normalization fallback (`:237-247`), **OneDrive-specific guidance** (`:254-270`), GroupByFolder restricted to MAME/DOSBox (`:309-326`).
- **Config-handler interception** (`:154-158`): first matching `IEmulatorConfigHandler` runs; returning `false` **vetoes the launch**.
- **Strategy selection** (`:170`): `_launchStrategies.FirstOrDefault(s => s.IsMatch(context))` ordered by `Priority` (`:67`).
- Finally (`:184-192`): resume gamepad, record play time (>5 s), update stats/history, raise `GamePlayed`.

### Regular emulator launch (`LaunchRegularEmulatorAsync`, `:826`)

- Per-emulator quirks (`:875-906`); archive extraction for Azahar/Citra/DuckStation/Ootake/Sameboy/Ymir/`ExtractFileBeforeLaunch` (`:935-965`); RetroArch `-L` and Xemu `-dvd_path` parameter validation (`:913-933`).
- Path resolution: emulator exe (`:1026-1038`), emulator folder (`:1041-1053`), containing system folder (`:1056`), ROM name (`:1060`), `ResolveParameterString` (`:1063-1070`).
- **Auto-append ROM** unless `%ROM%`/`%NAME%`/game placeholder present; MAME/Raine get the bare machine name (`:1080-1104`).
- `ProcessStartInfo` with redirected UTF-8 stdout/stderr (`:1121-1132`), waits for exit (`:1180`).

### Exit-code reporting (`CheckForExitCodeWithErrorAnyAsync`, `:1317`)

- Ignored: exit 0, `MemoryAccessViolation` (-1073741819), `DepViolation` (-1073740791) (`:1329`), RetroArch "File open/read error" (`:1335-1339`).
- RetroArch mkdir/permission (`:1342-1360`) and parameter issues (`:1363-1378`).
- MAME: ROM-set/unknown system/load-image/INI corruption (`:1381-1466`, incl. `MameConfigurationService.RestoreMameIniFromSample` at `:1455`).
- Generic failure → `CouldNotLaunchGameMessageBox` + **`AskAiToFixParameters`** (`:1472-1478`).
- `DoNotCheckErrorsOnSpecificEmulators` (`:1522-1550`): skips Kega Fusion, Project64, Emulicious, Speccy, ProSystem, fMSX (config `EmulatorsToSkipErrorChecking`).

### Elevation & AppLocker detection

`CheckApplicationControlPolicyService` (Core, `:16-35`): Win32 error classification —

| NativeErrorCode | Meaning | UI |
|---|---|---|
| 4551 (`ERROR_BLOCKED_BY_POLICY`) | Blocked by policy (locale-independent, AppLocker/WDAC) | `ApplicationControlPolicyBlockedMessageBoxAsync` |
| 5 + AppLocker/WDAC message (EN/ES/FR) | Blocked by policy | `ApplicationControlPolicyBlockedMessageBoxAsync` |
| 740 | Requires elevation | `ElevationRequiredMessageBoxAsync` |
| 1223 | User canceled UAC | silent |

Used in batch/shortcut/exe/emulator launch paths and in the Core external-tool launcher.

## Launch strategies (9)

Ordered by `Priority`; first `IsMatch` wins:

| Strategy | Priority | Applies to | Behavior |
|---|---|---|---|
| `DefaultLaunchStrategy` | 999 | everything else | `.BAT` → batch, `.LNK/.URL` → shortcut, `.EXE` → executable, else regular emulator launch |
| `ZipMountStrategy` | 30 | `.zip/.7z/.rar` + RPCS3 / ScummVM / XBLA | Windows: mount archive; load `EBOOT.BIN`, ScummVM auto-detect, or XBLA nested exe. Linux/macOS: extract to a temp directory and launch from there (same search logic) |
| `DosBoxLaunchStrategy` | 25 | DOSBox-family emulator + directory/archive/ISO/CHD | ISO/CHD mount, archive extract, `.conf/.bat/.exe/.com` detection or `DosBoxFileSelectionWindow`, temp conf, `-conf` append. Windows mounts ISO/CHD as a drive; Linux/macOS `imgmount`s ISO files directly and converts CHD with CHDSharp first. **DOSBox Pure** (standalone Unleashed or the RetroArch `dosbox_pure` core) receives `.zip`/`.dosz` content untouched so Pure keeps its per-content saves, save states and auto-start mappings |
| `ChdToCueStrategy` | 25 | `.chd` + 4DO / Raine | `ConvertChdToCueBinAsync` → launch `.cue` → delete temp |
| `XisoMountStrategy` | 20 | Cxbx + `.iso` / `.xiso` / `.cso` / `.zar` (display name or executable path) | mount through SimpleXisoDrive → launch the mounted `default.xbe` (Cxbx-Reloaded cannot read a raw XISO/CISO/ZArchive) |
| `XemuMountStrategy` | 20 | Xemu + `.cso/.zar` | SimpleXisoDrive mounts the image with the virtual `image.iso` option (`MountImageIsoAsync`, `--image-iso`) through Dokan (Windows) / FUSE 3 (Linux), then xemu is launched with `-dvd_path <mount>\image.iso`; unmounted when xemu exits |
| `CommanderGeniusLaunchStrategy` | 20 | Commander Genius + archive | resolve CG data path (Windows: Documents\Commander Genius; Linux/macOS: `~/.CommanderGenius` - LB-11), extract to `games\<zipname>`, `dir="games/<zipname>"` |
| `PbpToCueStrategy` | 15 | `.pbp` + Mednafen | `ConvertPbpToCueBinAsync` → launch `.cue` → clean temp |
| `ChdMountStrategy` | 10 | `.chd` (not RetroArch/DOSBox) + 19-emulator list | Xbox-ISO CHDs (xemu/Cxbx-Reloaded) are mounted through SimpleXisoDrive first on Windows and Linux (virtual `image.iso` / mounted `default.xbe`) and fall back to CHDMounter when the Dokan/FUSE driver is unavailable; other emulators mount via CHDMounter (Windows Dokan/WinFsp, Linux FUSE 3), find the launch file per emulator (EBOOT.BIN/default.xex/image.iso/default.xbe/`.bin`/`.cue`), regular launch; Linux falls back to the managed CHDSharp conversion when the mount is unavailable |

**DOSBox Pure containers:** when the emulator is DOSBox Pure (standalone `DOSBoxPure.exe` /
Unleashed, or the RetroArch `dosbox_pure` core), `.zip` and `.dosz` games are passed to the
emulator untouched instead of being extracted. This keeps Pure's per-content save files, save
states and auto-start mappings. Pure loads `dosbox.conf` from inside the ZIP when
`Emulation > Loading of dosbox.conf` is set to "Try 'dosbox.conf' in the loaded content". This
applies even when the system sets `ExtractFileBeforeLaunch` (Easy Mode's DOS systems set it for
classic DOSBox). Classic DOSBox/DOSBox-X/DOSBox Staging keep the extract-and-generate-conf
behavior.

## Extraction (`ExtractionService`)

`SimpleLauncher.Core\Services\ExtractFiles\ExtractionService.cs`

- `ExtractToTempAndGetLaunchFileAsync` (`:41`), `ExtractToFolderAsync` (`:70`); only 7z/zip/rar (`IsSupportedArchivePath`), unsupported formats are an expected input condition logged at Information + user box (bug #67537); **file-lock retry 10×1 s** (`:100-123`).
- **`.extraction_in_progress` marker** written before extract, removed on success. On failure only the marker plus the files written by that run are deleted — destination folders are never wiped (CORE-01), and tracked files are removed before the marker.
- **Disk-space check:** estimated size × 1.2 vs `DriveInfo.AvailableFreeSpace` → `DiskSpaceErrorMessageBoxAsync` + IOException (`:165-196`).
- **Path-traversal guard:** every entry must resolve under the destination root (`:199-219`, `:364-382`); the comparison is Ordinal on case-sensitive filesystems, and `DIR\FILE.BIN` entry names are normalized to the platform separator before combining (LB-16); random temp names (`:351-354`).
- **7-Zip fallback:** SharpCompress failure on `.7z` → `tools\SevenZip\7za.exe`/`_arm64.exe` on Windows, `tools/SevenZip/7zz`/`7zz_arm64` on Linux/macOS (`GetSevenZipExecutableName`, `:490-497`), args `x -o"dest" -y "archive"`, **30-minute timeout** with kill; on Unix the execute bits are set on 7zz before launch (LB-15).
- Temp root: `%TEMP%\SimpleLauncher` (`:20`); `ValidateAndFindGameFileAsync` (`:540`) searches `FileFormatsToLaunch` then any file.

## Mounting (Core `GameLauncher\MountFiles\`)

| Service | Backend | Details |
|---|---|---|
| `MountChdFiles` / `MountChdDrive` | `tools\CHDMounter\{win,linux}-{x64,arm64}\CHDMounter(.exe)` | Windows: Dokan check (`DokanValidation.IsDokanInstalled()`), args `/a "<chd>" /s:<consoleAlias>`, auto-picked drive, poll 240×500 ms (120 s max); Linux: FUSE check (`FuseValidation.IsFuseAvailable()`), explicit mount point under the temp folder, args `/s:<alias> "<chd>" "<mountPoint>"`, readiness poll 60×500 ms (30 s max), silent Information-level fallback to the managed conversion; console alias per system/emulator; unmount = SIGTERM (clean FUSE unmount) → SIGKILL fallback → `fusermount3 -u`/`umount` → mount-point removal; `DisposeAsync` verifies the release |
| `MountIsoFiles` | PowerShell `Mount-DiskImage` | drive letter from `Get-Volume` output (`:193-258`); 30 s PS timeout (`:225`); polls 10 s for mount (`:74`); finds `EBOOT.BIN` (`:95`); dismount in finally (`:317-342`); execution-policy detection (`:412+`) |
| `MountXisoFiles` / `MountXisoDrive` | `tools\SimpleXisoDrive\<rid>\SimpleXisoDrive` | Platform check first (macOS → Information "not supported" — LB-14); Dokan validation in the Windows path; **drive letter Z→D** selection; args `"<iso>" "Z:"`; polls for `default.xbe`; kill + 20 s wait on dispose. `MountImageIsoAsync` adds `--image-iso` and polls for `image.iso` instead (Xemu + `.cso/.zar`). Since 5.8.1 the tool's stdout/stderr and exit code are captured (thread-safely) and appended to the mount diagnostics at Information level. On Linux the service mounts through FUSE 3 into a launcher-owned mount point |
| `MountZipFiles` | `tools\SimpleZipDrive\<rid>\SimpleZipDrive` | Path-traversal validation always runs (platform-neutral simulated root, backslash entries normalized); Windows mounts a drive, polls 1 min for the drive and then polls for `EBOOT.BIN` while walking the mounted tree breadth-first (PS3 archives often wrap `PS3_GAME` in a title folder; bugs 70910-70916), falling back to a nested `.iso` for RPCS3; Linux mounts through FUSE 3 and falls back to extracting to `%TEMP%/SimpleLauncher/ZipLaunch/<guid>` (separator-normalized, containment-checked), finds `EBOOT.BIN` / nested `000D0000` file / ScummVM folder, then deletes the temp directory when the emulator exits |
| `DokanValidation` | P/Invoke `dokan2.dll` | `DokanVersion() > 0` (`:12-36`) |

## Conversions (`DiscConverter`)

`SimpleLauncher.Core\Services\Converters\DiscConverter.cs` — all with **5-minute timeout** + kill, temp files in `%TEMP%\SimpleLauncher`:

| Method | Tool | Args |
|---|---|---|
| `ConvertChdToIsoAsync` | CHDSharp (NuGet, managed) | DVD extraction (`ExtractToDirectory`) |
| `ConvertChdToCueBinAsync` | CHDSharp (NuGet, managed) | CD extraction to CUE/BIN (`cooked: true`) |
| `ConvertPbpToCueBinAsync` | PBPSharp (NuGet, managed) | `PbpFile.Open` → disc 1 → `ExtractToBinCue` |

## Emulator config handlers (21) & Core configuration services

**Interface:** `IEmulatorConfigHandler.IsMatch(name, path)` + `Task<bool> HandleConfigurationAsync(context)` (`IEmulatorConfigHandler.cs:16-23`); `false` vetoes launch (`GameLauncherService.cs:157`).

**Windows-only in Avalonia:** the handlers write the Windows config locations of each emulator (Documents/`%APPDATA%` paths, Windows file layouts), so `EmulatorConfigHandlerRegistration` registers them only on Windows — matching the hidden "Inject emulator config" menu — and Linux/macOS launches run no config handlers (LB-08).

**Pattern:** if `ShowSettingsBeforeLaunch` → modal `Inject*ConfigWindow` (user "Run" vs "Cancel"); else `XxxConfigurationService.InjectSettings(...)`.

| Handler (app) | Core service | Config file written |
|---|---|---|
| AresConfigHandler | AresConfigurationService | `settings.bml` |
| AzaharConfigHandler (catch `AzaharPermissionException` → msg, still launch) | AzaharConfigurationService | `qt-config.ini` |
| BlastemConfigHandler | BlastemConfigurationService | `default.cfg` |
| CemuConfigHandler | CemuConfigurationService | `settings.xml` |
| DaphneConfigHandler (no file — appends CLI args) | DaphneConfigurationService | none (`BuildArguments`) |
| DolphinConfigHandler | DolphinConfigurationService | `Dolphin.ini` (portable `User\Config\` else `%APPDATA%\Dolphin Emulator\Config`) |
| DuckStationConfigHandler | DuckStationConfigurationService | `settings.ini` |
| FlycastConfigHandler | FlycastConfigurationService | `emu.cfg` |
| MameConfigHandler (catch IO/Unauthorized → msg, still launch) | MameConfigurationService | `mame.ini` |
| MednafenConfigHandler | MednafenConfigurationService | `mednafen.cfg` |
| MesenConfigHandler | MesenConfigurationService | `settings.json` |
| Pcsx2ConfigHandler (catch `Pcsx2PermissionException` → msg, still launch) | PCSX2ConfigurationService | `PCSX2.ini` (portable `inis\`, emu dir, or `Documents\PCSX2\inis`) |
| RaineConfigHandler | RaineConfigurationService | `config\raine32_sdl.cfg` |
| RedreamConfigHandler | RedreamConfigurationService | `redream.cfg` |
| RetroArchConfigHandler | RetroArchConfigurationService | `retroarch.cfg` |
| Rpcs3ConfigHandler | RPCS3ConfigurationService | `config.yml` (YAML) |
| SegaModel2ConfigHandler | SegaModel2ConfigurationService | `EMULATOR.INI` |
| StellaConfigHandler | StellaConfigurationService | `stella.sqlite3` (SQLite upserts; sample DB copied if missing) |
| SupermodelConfigHandler | SupermodelConfigurationService | `Config\Supermodel.ini` |
| XeniaConfigHandler (swallows all exceptions) | XeniaConfigurationService | `xenia-canary.config.toml` + `xenia.config.toml` (or `Documents\Xenia\`) |
| YumirConfigHandler | YumirConfigurationService | `Ymir.toml` |

All services restore missing config files from `samples\{Emulator}\{file}` and produce the per-field settings consumed by the 21 `Inject*ConfigViewModel`s (settings persisted in `settings.xml` under `EmulatorSettings\{Emulator}`).

## AI parameter resolution

- **`ParameterResolverService`** (Core, `Services\ParameterResolver\ParameterResolverService.cs`): POST to relative `api/ParameterResolver/resolve` on the `ParameterResolverClient` (base `Urls:ParameterResolverApi`, 60 s), header `X-Api-Key` (from `AppConstants.GetApiKey()`), camelCase JSON. Request: `ParameterResolverRequest` (system name/folder, formats, flags); response: `ParameterResolverResult` (`SuggestedParameter`, `Explanation`). Non-2xx → null + error log; malformed JSON → null (logged); network errors propagate.
- **`AskAiToFixParameters`** (app, `Services\GameLauncher\AskAiToFixParameters.cs`): after a failed launch, prompts the user, shows a loading overlay, calls the resolver, shows a suggestion dialog, and on accept saves the new `EmulatorParameters` and reloads the system.

## Related docs

- [05 — Configuration](05-configuration.md)
- [07 — Core Services](07-core-services.md)
- [11 — Bundled Tools](11-bundled-tools.md)
- [18 — Emulator Parameters](18-emulator-parameters.md)
