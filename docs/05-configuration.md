# 05 — Configuration

> appsettings.json, settings.dat (SQLite), legacy settings.xml/system.xml, data-file locations, credentials.
> Related: [04 — Architecture](04-architecture.md) · [12 — Data Formats](12-data-formats.md)

## Overview of config layers

| Concern | Storage | Class |
|---|---|---|
| App-level keys (URLs, paths, lists) | `appsettings.json` (copied to output) | `Microsoft.Extensions.Configuration` |
| User preferences (UI, theme, gamepad, RA…) | `settings.dat` (SQLite `AppSettings` table; legacy `settings.xml` is LINQ-to-XML) | `SettingsManagerService` + `IAppDataStore` (`UnifiedSettingsDatabaseStore`) |
| System/game definitions | `settings.dat` (SQLite `Systems` table; legacy `system.xml`) | `SystemManagerService` / `SystemConfigurationWriterService` |
| Favorites / play history / RA data / MAME data | Favorites + play history in `settings.dat` (`Favorites`/`PlayHistory` tables); `history.dat`, `mame.dat`, `RetroAchievements.dat` (MessagePack) | see [12 — Data Formats](12-data-formats.md) |
| Credentials (RA) | Protected values inside `settings.dat` (`AppSettings`; legacy `settings.xml`): DPAPI on Windows, Base64 obfuscation on Linux/macOS | `WindowsCredentialProtector` |
| Emulator-specific settings | each emulator's own config file + `samples\{Emulator}\*` templates | `InjectEmulatorConfig` services |

## appsettings.json keys (as read in code)

| Key | Read by | Purpose |
|---|---|---|
| `Urls:GameImageUrl` | `App.xaml.cs:151-157` | Game cover API base (GameImageClient, 20 s) |
| `Urls:EasyModeApi` | `App.xaml.cs:159-169` | Easy Mode component manifest API |
| `Urls:GameClassificationApi` | `App.xaml.cs:171-177` | Store-game classification API (30 s) |
| `Urls:ParameterResolverApi` | `App.xaml.cs:179-190` | AI parameter resolver API (60 s) |
| `Urls:RetroAchievementsApi`, `Urls:RetroAchievementsRequest`, `Urls:RetroAchievementsSite` | `RetroAchievementsService.cs:43-45` | RA API base URLs (defaults to retroachievements.org) |
| `StatusBarTimeoutSeconds` | `StartupInitializationService.cs:74-88` | Status-bar auto-clear (default 3 s) |
| `RequiredFiles` | `CheckForRequiredFilesService` | Startup file check list (note: `GetValue<string[]>` does not bind arrays — the hardcoded default list is used in practice; documented in `CheckForRequiredFilesServiceTests`) |
| `AdditionalFolders` | `CreateDefaultSystemFoldersService` | Extra folders created per system |
| `SystemXmlPath` | `DataFileLocation` | Override for `system.xml` location |
| `LogPath` | Serilog bootstrap | Log file directory override |
| `EmulatorsToSkipErrorChecking` | `GameLauncherService.cs:1524` | Exit-code check skip list |
| `EasyModeCacheDur*` | Easy Mode | Cache duration keys (research note — verify exact key names when editing) |

## Data-file location resolution (`DataFileLocation`)

`SimpleLauncher.Core\Services\DataFileLocation.cs` decides where a data file lives:

1. **Portable mode**: `{AppBaseDir}\{fileName}` — used if the portable file exists **and** is newer than the LocalAppData copy.
2. **LocalAppData**: `%LocalAppData%\SimpleLauncher\{fileName}` — fallback when the portable file is missing or older.
3. `TryFallbackToLocalAppData` (`:122-141`) handles write failures by relocating.

Affected files (legacy): `settings.xml`, `favorites.dat`, `playhistory.dat`, `RetroAchievements.dat`, `system.xml` (via `SystemXmlPath`). The unified `settings.dat` has its own resolver (next section).

## Unified database (`settings.dat`)

The app persists **all** user data in one SQLite database (`settings.dat`; the archived WPF reference used the same shared format).
`UnifiedSettingsDatabase.ResolveDatabasePath` (Core, reached through `IAppDataStore`) decides where it lives:

1. **An existing database always wins**: a portable `settings.dat` next to the exe is kept;
   when both a portable and a per-user copy exist, the newest one is used.
2. **No database yet**: Windows keeps portable mode for a writable exe folder (zip installs);
   Linux and macOS always default to the per-user data folder (`~/.local/share/SimpleLauncher` on
   Linux, `~/Library/Application Support/SimpleLauncher` on macOS) because the extracted app
   folder is writable there and user data belongs in the per-user location (the same folder as
   logs, window bounds and the legacy backups).

See [12 — Data Formats](12-data-formats.md#unified-database-settingsdat) for the schema,
migration and merge behavior. The legacy files below are still read (first-launch migration)
and can be exported, but the database is the live store.

When the bundled native SQLite library (`e_sqlite3`) cannot be loaded - for example an
application-control policy or antivirus blocks it, or the native asset is missing - the app detects
the condition once (Information level, never a bug report), disables `settings.dat` for the session
and falls back to the legacy files (`settings.xml`, `system.xml`, `favorites.dat`,
`playhistory.dat`), so preferences, systems, favorites and play history keep saving. The migration
leaves the legacy files untouched and the next launch retries; once the library loads again the
database is used as before.

## settings.xml (`SettingsManagerService`) — legacy

`SimpleLauncher.Core\Services\SettingsManager\SettingsManagerService.cs`

- **File:** `DefaultSettingsFilePath = "settings.xml"` (`:221`); load `:287-322`, save `:565-685`.
- **Load:** `XElement.Load`; missing or corrupt → defaults + save. `LoadFromXml` (`:395-560`) validates values against whitelists (`:23-33`) and reads both `<Application>` children and legacy root-level elements.
- **Save:** read-lock snapshot (`CopyFrom`) on a worker thread (serialized by a save semaphore), `BuildXElement` on the snapshot, then `AtomicFileWriter` with 3 retry attempts and exponential backoff; portable mode falls back to LocalAppData only after those retries; serialization and save failures show the `FailedToSaveSettings` dialog. See `SettingsManagerService.Save.cs`. A credential that cannot be protected aborts the save (`CredentialProtectionException`) instead of writing an empty value over the stored secret; `ImportAppSettings` merges over the current exported values so missing keys keep their current settings.

Persisted categories (`:38-155`): thumbnail sizes (games + system screen), `GamesPerPage`, `ShowGames`, `ViewMode`, `EnableGamePadNavigation`, `VideoUrl`/`InfoUrl` templates, `BaseTheme`/`AccentColor`/`StyleVariant`/`Language`, `DeadZoneX`/`DeadZoneY`, `ButtonAspectRatio`, `FilenameDisplayMode`, `DisplayMachineName`, filename/machine-name font sizes, `EnableFuzzyMatching` + `FuzzyMatchingThreshold` + `EnableAnnotationStripping`, notification sound setting, RA credentials (`RaUsername`/`RaApiKey`/`RaPassword`/`RaToken`, **protected** via `EncryptString/DecryptString` `:225-264` - DPAPI on Windows, Base64 obfuscation on Linux/macOS - written protected in `BuildXElement` `:717-719`), overlay-button booleans, emulator-section expansion states, `SystemPlayTimes`.

Plus 21 emulator settings classes (`SettingsManager\EmulatorSettings\`: Ares…Yumir incl. Xenia, Yumir, Mesen, Rpcs3…) used by the inject-config ViewModels.

## system.xml (`SystemConfigurationWriterService`)

`SimpleLauncher.Core\Services\SystemConfiguration\SystemConfigurationWriterService.cs`

Schema (as written by `CreateSystemXElement`, `:250-303`):

```xml
<SystemConfigs>
  <SystemConfig>
    <SystemName>Nintendo SNES</SystemName>
    <SystemFolders><SystemFolder>.\roms\Nintendo SNES</SystemFolder>…</SystemFolders>
    <SystemImageFolder>.\images\Nintendo SNES</SystemImageFolder>
    <FileFormatsToSearch><FormatToSearch>zip</FormatToSearch>…</FileFormatsToSearch>
    <GroupByFolder>false</GroupByFolder>
    <DisableRecursiveSearch>false</DisableRecursiveSearch>
    <ExtractFileBeforeLaunch>true</ExtractFileBeforeLaunch>
    <FileFormatsToLaunch><FormatToLaunch>smc</FormatToLaunch>…</FileFormatsToLaunch>
    <Emulators>
      <Emulator>
        <EmulatorName>RetroArch Snes9x</EmulatorName>
        <EmulatorLocation>%BASEFOLDER%\emulators\RetroArch\retroarch.exe</EmulatorLocation>
        <EmulatorParameters>-L "%EMULATORFOLDER%\cores\snes9x_libretro.dll" -f</EmulatorParameters>
        <ReceiveANotificationOnEmulatorError>true</ReceiveANotificationOnEmulatorError>
        <ImagePackDownloadLink1..5>…</ImagePackDownloadLink1..5>
        <ImagePackDownloadExtractPath>…</ImagePackDownloadExtractPath>
      </Emulator>
    </Emulators>
  </SystemConfig>
</SystemConfigs>
```

Write behavior: alphabetically sorted (ordinal-ignore-case), XML-UTF8-indented, temp file + `File.Move`, 3 retries with 500 ms backoff, `SystemExists` case-insensitive. `EmulatorXmlHelpers` (`SettingsManager\EmulatorXmlHelpers.cs`) reads typed values with a fallback chain: section element → flattened root element (`{SectionName}{PropertyName}`) → default.

Interfaces: `ISystemManager` (`SystemName`, `SystemFolders`, `PrimarySystemFolder`, `SystemImageFolder`, `FileFormatsToSearch`, `FileFormatsToLaunch`, `Emulators`, `GroupByFolder`, `DisableRecursiveSearch`, `ExtractFileBeforeLaunch`) and `IEmulator` (`EmulatorName`, `EmulatorLocation`, `EmulatorParameters`, `ReceiveANotificationOnEmulatorError`, `ImagePackDownloadLink1..5`, `ImagePackDownloadExtractPath`).

## Path placeholders

Resolved at launch time by `PathHelper`/`ResolveParameterString` (`GameLauncherService.cs:1063-1070`):

| Placeholder | Meaning |
|---|---|
| `%BASEFOLDER%` | Directory of `SimpleLauncher.exe` |
| `%SYSTEMFOLDER%` | First `<SystemFolder>` of the current system |
| `%EMULATORFOLDER%` | Directory of the emulator executable |
| `%ROM%` | Full path of the ROM (path + extension) |
| `%NAME%` | ROM name without path/extension |
| `%ROMSYSTEMFOLDER%` | The system folder that contains the selected ROM |

If none of the ROM placeholders is present, the ROM path is auto-appended (MAME/Raine get the bare machine name instead).

## Credentials

- `ICredentialProtector` → `WindowsCredentialProtector` (DPAPI, `DataProtectionScope.CurrentUser`, fixed entropy `"SimpleLauncher.Salt"`; Base64 ciphertext; empty in → empty out; tampered data → null). Used for RA credentials and DuckStation token encryption.
- On Linux/macOS, where this app has no OS keychain, the same class uses a portable fallback: Base64 encoding (obfuscation only, **not encryption**) with an Information log on first use. This matches [Privacy](privacy.md).
- `NoOpCredentialProtector` exists in tests.

## Related docs

- [04 — Architecture](04-architecture.md)
- [06 — Systems & Launch](06-systems-and-launch.md)
- [12 — Data Formats](12-data-formats.md)
- [18 — Emulator Parameters](18-emulator-parameters.md)
