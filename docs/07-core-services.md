# 07 — Core Services Catalog

> Every service class in `SimpleLauncher.Core\Services\`, grouped by area.
> Related: [04 — Architecture](04-architecture.md) · [06 — Systems & Launch](06-systems-and-launch.md)

All Core services follow the same conventions: Serilog `ILogger` injected (global `using Serilog`), `InternalsVisibleTo` for app/tests, no WPF dependencies. Interfaces live in `SimpleLauncher.Core\Interfaces\` and are the DI registration types; implementations are wired through constructor injection in the Avalonia composition root (`SimpleLauncher.Avalonia\Composition\AvaloniaServiceRegistration.cs`), not `App.ServiceProvider` lookups (see [04 - Architecture](04-architecture.md#dependency-injection)).

## Settings & configuration

| Class | Purpose / key API |
|---|---|
| `SettingsManager\SettingsManagerService` | User preferences (`settings.dat` SQLite; legacy `settings.xml`): load/save with atomic writes through `AtomicFileWriter`, 3 retry attempts with exponential backoff before the portable-mode LocalAppData fallback, whitelist validation, protected RA credentials (DPAPI on Windows; Base64 obfuscation on Linux/macOS). Serialization failures surface the save-error dialog. See [05 — Configuration](05-configuration.md) |
| `UnifiedSettings\IAppDataStore` / `UnifiedSettingsDatabaseStore` | Storage boundary for settings, systems, emulator configs, favorites, play history and play times; the SQLite-backed store is the only caller of the internal `UnifiedSettingsDatabase` (architecture-guarded) |
| `SettingsDatabase\UnifiedSettingsDatabase` (internal) | Schema/read/write for the shared `settings.dat` (app + emulator settings, favorites, play history, systems, play times); versioned schema with newer-schema protection |
| `Avalonia\Services\SettingsDatabase\AvaloniaLegacyMigrator` | First-launch/merge migration of `settings.xml`, `system.xml`, `favorites.dat`, `playhistory.dat` into `settings.dat` with verification and `.bak` shelving; thread-safe once-per-database-path guard (WPF reference archived at `wpf-reference-archive`) |
| `SettingsManager\EmulatorXmlHelpers` | Static typed XML readers (`ReadBool/ReadInt/ReadDouble/ReadString`) with section → flattened-root → default fallback |
| `SettingsManager\EmulatorSettings\*` (21) | `XxxSettings` classes (Ares…Yumir) backing the inject-config dialogs; stored in `settings.dat` (`EmulatorSettings`; legacy `settings.xml`) |
| `SystemConfiguration\SystemConfigurationWriterService` | Read/write/delete/`SystemExists` on `system.xml` or the unified database via `IAppDataStore`; alphabetical sort, retry through `AtomicFileWriter`. Delete rethrows failures after classifying expected environment conditions at Information so callers can report the failure instead of false success. See [05](05-configuration.md#systemxml) |
| `DataFileLocation` | Portable vs `%LocalAppData%\SimpleLauncher` file resolution (portable wins if newer) |
| `FileSystem\AtomicFileWriter` | Shared unique-temp + retrying-replace writer for durable files (system/settings/favorites/play history, store shortcuts, emulator configs, caches, icons) |

## Paths, files & cleanup

| Class | Purpose |
|---|---|
| `CheckPaths\PathHelper` | `ResolveRelativeToAppDirectory`, `TryGetExistingDirectory`, path normalization (used everywhere); `GetLongPath` applies the Windows `\\?\` prefix only on Windows (POSIX paths are returned untouched); on Unix both `%BASEFOLDER%\...` configs and bare relative values like `tools\retroarch\retroarch` resolve with normalized separators (LB-13). `BaseFolder` is the executable folder for portable builds and the per-user data folder for AppImage/Flatpak/macOS `.app` installs |
| `CheckPaths\CheckPath` | Path existence/validity checks incl. extended-length paths (Windows-only prefix); `IsValidEmulatorExecutablePath` accepts only `.exe`/`.bat`/`.lnk` on Windows and any existing file on Unix (extensionless binaries, AppImages, `.sh`/`.run` wrappers) |
| `CheckPaths\ExecutableFileFilter` | Platform-aware file-dialog filters for emulator pickers: `*.exe;*.bat` on Windows, "All Files" on Linux/macOS where binaries are extensionless or `.AppImage`/`.sh` |
| `CheckIfDirectoryIsWritable\DirectoryValidationService` / `CheckIfDirectoryIsWritableService` | Writability probe (temp write+delete) |
| `CheckForFileLock\FileLockService` / `CheckForFileLockService` | Detect/retry on locked files |
| `CleanAndDeleteFiles\DeleteFilesService` (+ legacy `DeleteFiles`) | Best-effort file/dir deletion |
| `CleanAndDeleteFiles\CleanTempFolderService` (+ legacy `CleanTempFolder`) | Delete temp extraction dirs; `.extraction_in_progress` partial cleanup |
| `CleanAndDeleteFiles\CleanSimpleLauncherFolderService` | Cleanup of the app folder (trash/temp) at startup |
| `CheckForRequiredFilesService` | Startup check that shipped files exist → missing-file dialog |
| `CreateDefaultSystemFoldersService` | Creates system/image/additional folders (`AdditionalFolders`) for a new system under `PathHelper.BaseFolder`, so read-only AppImage/Flatpak/macOS `.app` installs write to the per-user data folder |

## Launch, mount & convert

| Class | Purpose |
|---|---|
| `GameLauncher\Strategies\DefaultLaunchStrategy` | Fallback strategy (priority 999): bat/lnk/exe/regular emulator launch |
| `GameLauncher\Strategies\XisoMountStrategy` | Cxbx + `.iso`/`.xiso`/`.cso`/`.zar` → SimpleXisoDrive mount → `default.xbe` |
| `GameLauncher\Strategies\XemuMountStrategy` | Xemu + `.cso/.zar` (Dokan on Windows, FUSE 3 on Linux): SimpleXisoDrive `MountImageIsoAsync` (`--image-iso`) → xemu `-dvd_path <mount>\image.iso` |
| `GameLauncher\Strategies\ZipMountStrategy` | RPCS3/ScummVM/XBLA archive mounting (Windows: SimpleZipDrive; Linux/macOS: temp extraction) |
| `GameLauncher\MountFiles\MountChdFiles` / `MountChdDrive` | CHDMounter orchestration (Windows: Dokan check, `/a` auto-picked drive, poll 120 s, kill+20 s unmount; Linux: FUSE check, explicit mount point, readiness poll 30 s, silent Information-level fallback to the managed CHDSharp conversion, SIGTERM → SIGKILL → `fusermount3` unmount and mount-point removal on dispose; unknown architectures fall back to the x64 tool name instead of throwing) |
| `GameLauncher\MountFiles\MountIsoFiles` | PowerShell `Mount-DiskImage` / `Dismount-DiskImage`, EBOOT.BIN discovery; dismount cleanup is registered before mounting so failed/timed-out/cancelled mounts still dismount |
| `GameLauncher\MountFiles\MountXisoFiles` / `MountXisoDrive` | SimpleXisoDrive: Windows Dokan (drive letter Z→D) / Linux FUSE 3 (launcher-owned mount point), `default.xbe` poll; `MountImageIsoAsync` uses `--image-iso` and polls `image.iso`; `IsMountBackendAvailable` reports whether the Dokan/FUSE driver stack is present so callers with a fallback can skip a failing mount attempt; macOS → Information "not supported" |
| `GameLauncher\MountFiles\MountZipFiles` | Archive mounting (Windows: zip to virtual drive; Linux/macOS: extract to a temp directory and launch from there); cancellation tokens flow to extracted-archive and ScummVM fallbacks, and archive inspection rejects path-traversal entries (including all-dot/space segments) while allowing names such as `game..iso` |
| `GameLauncher\MountFiles\Iso9660ImageReader` | Lists the files of a cooked ISO9660 image (chdman/CHDSharp `extractcd` data track, DVD ISO) — primary 8.3 names, used by the DOSBox CHD fallback on Linux/macOS |
| `GameLauncher\MountFiles\FindEbootBin`, `FindDefaultXbe`, `FindDefaultXex`, `FindImageIso`, `FindBinFile`, `FindCueFile`, `FileFinderService` | Launch-file discovery inside mounted volumes |
| `GameLauncher\MountFiles\DokanValidation` | P/Invoke `dokan2.dll` version check |
| `GameLauncher\ValidateBatchFile` | Pre-execution validation of batch files (missing paths) |
| `ExtractFiles\ExtractionService` | Archive extraction: lock retry, disk-space check, path-traversal guard (platform-aware prefix comparison, backslash entry names normalized - Windows-authored archives extract into real folders on Linux, LB-16), 7-Zip fallback (Unix execute bit ensured before launch, LB-15), `.extraction_in_progress` marker, optional cancellation tokens; cancellation/failure cleanup removes only files created by that run (including 7za fallback) and preserves pre-existing destination files. See [06](06-systems-and-launch.md#extraction) |
| `Converters\DiscConverter` | CHD→ISO/CUE-BIN and PBP→CUE-BIN with the managed CHDSharp/PBPSharp libraries (5-min timeouts) |
| `BundledTools\BundledToolPathResolver` | Resolves the per-OS/architecture helper payloads under `tools\` (mount, hashing and extraction helpers). See [11](11-bundled-tools.md) |

## Search, scan & data

| Class | Purpose |
|---|---|
| `GetListOfFiles\GetListOfFilesService` | Enumerate files (filters, recursion) |
| `FindCoverImage\FindCoverImageService` | Cover lookup with fuzzy matching (Jaro-Winkler) + annotation stripping; fuzzy is scoped to the selected system, cached per folder index, and large folders use a length-indexed candidate window |
| `MameManager\MameManagerService` | Loads `mame.dat` (MessagePack), machine descriptions |
| `MameData\MameDataService` | App-facing MAME data access (`Machines`, `Lookup`) |
| `RomHistory\RomHistoryLoader` | Loads ROM history: `history.dat` (MessagePack) with `history.xml` fallback |
| `SanitizeInputString\InputSanitizerService` / `SanitizeInputSystemName` | Input/name sanitization |
| `CheckApplicationControlPolicyService` | Win32 error classification (elevation 740, AppLocker 5, canceled 1223) and Unix errno mapping for invalid executables (8 ENOEXEC / 13 EACCES — LB-18) |
| `UsageStats\Stats` | Anonymous usage-statistics API calls (with timeout) |

## Frontend import

| Class | Purpose |
|---|---|
| `FrontendImport\FrontendImportModels` | Neutral import model (`FrontendImportOptions`, `FrontendImportPreview/System/Game`) and the `IFrontendImportReader` contract |
| `FrontendImport\LaunchBoxImportReader` | Reads `Data\Platforms\<Platform>.xml`, resolves application paths against the LaunchBox root, matches `Images\<Platform>\Box - Front\[Region]\<Title>[-NN].<ext>`, and reads favorite/play count/play time/`LastPlayedDate` |
| `FrontendImport\EsDeImportReader` | Reads `gamelists\<system>\gamelist.xml`, resolves `./` paths against the `ROMDirectory` setting, matches media by ROM stem under `downloaded_media\<system>\<type>`, and reads favorite/play count/play time/last played |
| `FrontendImport\PlayniteImportReader` | Copies Playnite 10 `library\games.db`/`platforms.db` to a temporary folder, opens the copies with LiteDB 5's v4-to-v5 upgrade (BsonDocument only, no `_type` deserialization), resolves platform IDs and `files\` covers, and imports ROMs plus user data; Playnite's own files are never modified |
| `FrontendImport\FrontendImportPathHelper` | Expands `~` and normalizes separators for cross-platform XML paths |

The Avalonia coordinator (`SimpleLauncher.Avalonia\Services\FrontendImport\FrontendImportService`) maps platform names to the canonical system names, merges folders/formats into existing systems, copies covers, and imports favorites/play history idempotently. See [23 - Frontend Import](23-frontend-import.md).

## Download & Easy Mode

| Class | Purpose |
|---|---|
| `DownloadService\DownloadManager` | HTTP downloads with progress, retry + exponential backoff, disk-space check, cancellation; single-file emulator downloads (`.AppImage`/`.run`/`.sh`) are installed directly with Unix execute bits instead of being extracted (bug #67537) |
| `DownloadService\FormatFileSizeService` (+ `FormatFileSize`) | Human-readable file sizes |
| `EasyMode\EasyModeManager` | Easy Mode manifest: systems → emulator/core/image-pack download links (+ cache) |

## Emulator config injection (`InjectEmulatorConfig\`)

21 `XxxConfigurationService` classes — one per emulator (Ares, Azahar, Blastem, Cemu, Daphne, Dolphin, DuckStation, Flycast, MAME, Mednafen, Mesen, PCSX2, Raine, Redream, RetroArch, RPCS3, SegaModel2, Stella, Supermodel, Xenia, Yumir) — plus `AzaharPermissionException` and `Pcsx2PermissionException`. Each writes the emulator's own config file from the `XxxSettings` object; missing files are restored from `samples\{Emulator}\*`. Details in [06 — Systems & Launch](06-systems-and-launch.md#emulator-config-handlers).

## RetroAchievements

| Class | Purpose |
|---|---|
| `RetroAchievements\RetroAchievementsManager` | RA data store (`RetroAchievements.dat`, MessagePack): game info, achievements, recently played, completion progress. Read-only installs load the bundled database; a missing/empty file is logged at Information |
| `RetroAchievements\RetroAchievementsSystemMatcher` | `SystemMappings` (official name → console ID + aliases), best-match/alias lookups |
| `RetroAchievements\RetroAchievementsFileHasher` | Hash logic: standard MD5, header-based (NES/SNES/Atari…), N64 byte-swap, arcade filename, Arduboy line-endings |
| `RetroAchievements\RetroAchievementsHashScanner` | Background per-system hash scans with resume and `HashVersion`; `IsScanUpToDateAsync` also compares an input fingerprint (paths, sizes, last-write times) so replaced/renamed ROMs invalidate the cache; cancellation during archive hashing stays quiet |
| `RetroAchievements\RetroAchievementsEmulatorConfiguratorService` | Inject RA credentials into RetroArch, PCSX2, DuckStation (encrypted token), PPSSPP (+ `.dat`), Dolphin, Flycast, BizHawk (JSON); restore from samples |
| `RetroAchievements\EncryptDuckStationToken` | DuckStation token encryption |
| `PlatformServices\WindowsCredentialProtector` | DPAPI protect/unprotect on Windows; Base64 obfuscation fallback on Linux/macOS (`ICredentialProtector`) |

## Input, audio & UI helpers

| Class | Purpose |
|---|---|
| `GamePad\GamePadController` | Windows: XInput + DirectInput (SharpDX) mouse/keyboard simulation, dead zones, reconnect. Linux/macOS: `SdlGamepadBackend` (Hexa.NET.SDL2, bundled native `libSDL2`) raises `InputChanged` snapshots that the Avalonia app's `GamepadNavigationService` turns into focus/activation/context-menu/scroll actions |
| `PlaySound\PlaySoundEffects` | NAudio 3 sound effects - Media Foundation + WaveOut (Windows) / managed MP3 (NLayer) + WAV decoders, libsndfile for other formats, ALSA output (Linux) / system `afplay` CoreAudio backend (macOS); missing dependency/device or corrupt file logs Information (never bug-reported); respects settings |
| `AudioInputService` | Audio input abstraction |
| `HasImage` / Avalonia image helpers | Image loading with `default.png` fallback (the WPF `WpfImageLoader` is in the archive tag `wpf-reference-archive`) |
| `TakeScreenshot\WindowManager` | Enumerate top-level windows for screenshots |
| `SimpleLauncher.Diagnostics\OperatingSystemDetails` | Cross-platform OS version detection for bug reports (Windows, Linux, macOS) |

## Debug & bug reports

| Class | Purpose |
|---|---|
| `DebugAndBugReport\BugReportApiSink` (Core adapter) | Keeps the DI initialization contract; the shared sink in `SimpleLauncher.Diagnostics\BugReportApiSink` queues Warning+ events, POSTs to the bug-report API with the complete environment/error/exception block, and writes `error.log`/`error_user.log`/`critical_error.log` on failure |

## Dialogs & recovery

Keyed dialog requests use `IUserDialogService` with `UserDialogRequest`/`UserDialogText`; workflow coordinators live under `Services\Dialogs\` (`RecoveryDialogCoordinator`, `MountDialogCoordinator`, `DownloadDialogCoordinator`, `LaunchErrorDialogCoordinator`, `ConfigurationInjectionDialogCoordinator`, `EmulatorErrorDialogCoordinator`, `UpdateDialogCoordinator`). `IApplicationRecoveryService` supplies reinstall/shutdown actions, `IExternalLinkService` opens URLs/folders, and `IUserDialogAvailability` lets recovery prompts skip when no dialog owner exists. The legacy per-message `IMessageBoxLibraryService` contract was retired; the Avalonia adapter (`MessageBoxLibraryService`) is a small localization/display layer.

## Interfaces (`SimpleLauncher.Core\Interfaces\`)

Contracts for all of the above: `IAppDataStore` (`Services\UnifiedSettings`), `IApplicationLifetime`, `IApplicationRecoveryService`, `IAudioInputService`, `ICleanSimpleLauncherFolderService`, `ICleanTempFolderService`, `ICredentialProtector`, `IDeleteFilesService`, `IDirectoryValidationService`, `IDiscConverter`, `IDispatcherService`, `IEmulator`, `IEmulatorConfigHandler`, `IEmulatorSettings`, `IExternalLinkService`, `IExtractionService`, `IFileFinderService`, `IFileLockService`, `IFilePickerService`, `IFindCoverImageService`, `IFormatFileSizeService`, `IGetListOfFilesService`, `IIconExtractor`, `IImageLoader`, `IInputSanitizerService`, `ILaunchStrategy`, `ILauncherService`, `ILoadingState`, `IMameDataService`, `IMessageDialogService`, `IMountChdFiles`, `IMountIsoFiles`, `IMountXisoFiles`, `IMountZipFiles`, `IPaginationHost`, `IPaginationService`, `IParameterResolverService`, `IPlatformCapabilities`, `IPlaySoundEffects`, `IResourceProvider`, `IRetroAchievementsEmulatorConfiguratorService`, `IRetroAchievementsFileHasher`, `IRetroAchievementsHasherTool`, `IRetroAchievementsHashScanner`, `IRetroAchievementsHashStore`, `IRetroAchievementsSystemMatcher`, `ISearchOrchestratorService`, `ISteamVdfParser`, `ISystemConfigurationWriterService`, `ISystemManager`, `IUiResetHost`, `IUiResetService`, `IUserDialogAvailability`, `IUserDialogService`, `IWindowContext`.

## Models (`SimpleLauncher.Core\Models\`)

Data types: `LaunchContext`, `Emulator`/`IEmulator`, `SystemManagerConfig`, `GameButtonTag`, `GameListViewItem`, `Favorite`, `PlayHistoryItem`, `DosBoxFileItem`, `HistoryData`/`EntryData`/`ItemData`/`SoftwareData`, `MameMachineData`, `Ra*` (see [09](09-retroachievements.md)), `ParameterResolverRequest/Result`, `GameImageApiResponse`, `GameClassificationItem/Response`, store models (`EpicInstalledApp`, `GogGameInfo`/`GogPlayTask`, `RockstarGameDef`, `BNetAppDef`, `StoreAppInfo`, `TagOption`), `SystemPlayTime`, `SystemStatsData`/`GlobalStatsData`, `SystemValidationResult`, `WindowItem`, `DownloadButtonState`/`DownloadProgressEventArgs`, `GamePlayedEventArgs`, `EventArgs<T>`, `BoolConverter` (0/1 JSON), `MessageBoxButton/Image/Result` (WPF-independent enums).

## Related docs

- [04 — Architecture](04-architecture.md)
- [05 — Configuration](05-configuration.md)
- [06 — Systems & Launch](06-systems-and-launch.md)
- [09 — RetroAchievements](09-retroachievements.md)
- [12 — Data Formats](12-data-formats.md)
