# 10 — Game Scanning

> Automatic detection of games from modern PC storefronts.
> Related: [07 — Core Services](07-core-services.md) · [11 — Bundled Tools](11-bundled-tools.md)

**Platform note:** storefront scanning runs on Windows, Linux and macOS. Windows uses the registry and
store databases; Linux uses Steam/Heroic/Lutris databases and `.desktop` entries; macOS uses Steam/Epic/GOG
manifests, native `.app` bundles and CrossOver bottles. The resulting system is named **Microsoft Windows**,
**Linux** or **macOS** and uses `.url`/`.lnk`/`.bat` on Windows and `.url`/`.sh` on the Unix platforms.

## Orchestration (`GameScannerService`)

`SimpleLauncher.Avalonia\Services\GameScan\GameScannerService.cs`

- `ScanForStoreGamesAsync`: resolves the platform system name and file formats (`GetPlatformSystemName`,
  `GetPlatformFileFormats`), computes `roms\<platform>` + images, reuses an existing system's paths, then runs
  **all scanners in parallel** (`Task.WhenAll`, each on the thread pool and isolated so one bad store database
  cannot discard the others' results). The system entry is saved **only when at least one game
  shortcut was created**: an empty scan leaves the configuration empty so the first-run wizard can start.
- **Concurrency and file safety:** concurrent `ScanForStoreGamesAsync` calls share the scan that is
  already running, and every shortcut/script/icon is written through `AtomicFileWriter` (unique
  `.tmp` file in the target folder + a retrying move). An overlapping scan, antivirus or cloud sync
  can hold a newly created file open for a few milliseconds, so a direct write used to fail with
  "used by another process" or GDI+ "generic error" (bugs 70960-70964).
- `IgnoredGameNames`: Steamworks Common Redistributables, Unreal Engine, Fab UE Plugin, Quixel Bridge, DirectX, Google Earth VR, Spacewar, PC Health Check, Rockstar Games Launcher, Battle.net, Ubisoft Connect.
- **Image handling:** `TryDownloadImageFromApiAsync` (`GameImageClient`, 2 attempts with 5 s retry), `FindAndSaveGameImageAsync`, `ExtractIconFromGameFolderAsync`, `FindMainExecutable` heuristics (name match → contains → largest non-setup/launcher/unins exe), `TryGetExeFiles` (returns null instead of throwing when the folder vanished between the `Directory.Exists` check and enumeration — Microsoft Store `WindowsApps` race).
- **Interface:** `IGamePlatformScanner.ScanAsync(GameScannerService, ILogger, windowsRomsPath, windowsImagesPath, ignoredGameNames)` — single method, one class per storefront.
- **Shared registry reader:** `UninstallRegistryReader` mirrors Playnite's `Programs.GetUnistallProgramsList`: HKLM and HKCU, 64-bit and 32-bit views. GOG, Battle.net, Rockstar and EA use it so per-user and 64-bit-only installs are not missed.
- **Shared name normalization:** `StoreGameName.RemoveTrademarks` strips `™`/`®`/`©` before a store name becomes a shortcut file name.

## Windows scanners (`Services\GameScan\`)

| Scanner | Data source | Output |
|---|---|---|
| `ScanAmazonGames` | SQLite `%LOCALAPPDATA%\Amazon Games\Data\Games\Sql\GameInstallInfo.sqlite` (read-only) | `.url` → `amazon-games://play/{id}` |
| `ScanBattleNetGames` | registry uninstall keys (HKLM/HKCU, both views) + `%PROGRAMDATA%\Battle.net\Agent\product.db` fallback; `BNetAppDef` internal-id→ProductId map (longest id first, so `w1r`/`w2r` remasters beat `w1`/`w2`) | `.url` → `battlenet://{ProductId}`; classics get `.bat` launching the exe |
| `ScanEaGames` | registry `Electronic Arts\EA Core\Installed Games` (HKLM/HKCU, both views) + game-classification API (`GameClassificationClient` → `api/GameIdentification/IsAGame`, same as Microsoft Store) | `.url` → `origin2://game/launch?offerIds={contentId}` (only confirmed games) |
| `ScanEpicGames` | `Manifests\*.item` (source of truth; display name, categories, catalog IDs, launch exe) with `LauncherInstalled.dat` used only to repair stale install locations; filters DLC/plugins/engines | `.url` → `com.epicgames.launcher://apps/{namespace}%3A{catalogItemId}%3A{app}?action=launch&silent=true` (app-only fallback) |
| `ScanGogGames` | registry uninstall keys (Publisher `GOG.com`, HKLM/HKCU); DLC via `goggame-{id}.info` `RootGameId`; requires a primary play task | `.bat` for a primary `FileTask` (arguments + working directory) or `.url` for a primary `URLTask` |
| `ScanHumbleGames` | JSON `%APPDATA%\Humble App\config.json` → `game-collection-4` | `.url` → `humble://launch/{machineName}` |
| `ScanItchioGames` | `%APPDATA%\itch\db\butler.db` `caves`/`games` (custom install folders + classification) with the legacy `%APPDATA%\itch\apps` + `.itch.toml` fallback; prefers the action named `play`, preserves `args`, supports URL actions | `.bat` or `.url` for the play action |
| `ScanMicrosoftStoreGames` | PowerShell `Get-StartApps`/`Get-AppxPackage` (30 s timeout) + game-classification API; logo extraction | `.bat` → `start "" "shell:AppsFolder\{AppId}"` |
| `ScanRockstarGames` | registry uninstall regex (HKLM/HKCU, both views) + `RockstarGameDef` TitleId map | `.url` → `rockstargames://launch/{titleId}` |
| `ScanSteamGames` | registry SteamPath + `libraryfolders.vdf` (numeric library keys) + `appmanifest_*.acf`; requires `StateFlags` `FullyInstalled`, skips soundtracks, runtimes, Proton builds and stale installs; GoldSrc `liblist.gam` and Source `gameinfo.txt` mods from the Steam registry paths | `.url` → `steam://rungameid/{appId}`; mods `steam://run/{baseAppId}//-game "{mod}"`; copies Steam artwork |
| `ScanUplayGames` | registry `HKLM\SOFTWARE\Ubisoft\Launcher\Installs` (32 & 64-bit views) | `.url` → `uplay://launch/{gameId}` |

## Cross-platform scanner

| Scanner | Data source | Output |
|---|---|---|
| `ScanSteamShortcuts` | `userdata/<account>/config/shortcuts.vdf` (binary VDF) under the Windows Steam install or the Linux/macOS Steam roots; visible non-Steam shortcuts | `.url` → `steam://rungameid/{64-bit shortcut id}` (same composition as the Playnite add-on) |

## Linux scanners

| Scanner | Data source | Output |
|---|---|---|
| `ScanSteamUnixGames` | native `~/.local/share/Steam` / `~/.steam/steam`, Flatpak `~/.var/app/com.valvesoftware.Steam/...`; `libraryfolders.vdf` + `appmanifest_*.acf` (same `FullyInstalled`, soundtrack, runtime/Proton and stale-install filters as Windows) | `.url` → `steam://rungameid/{appId}` |
| `ScanHeroicGames` | `~/.config/heroic` / `~/.var/app/com.heroicgameslauncher.hgl/config/heroic`: legendary, GOG and Nile `installed.json` (plus standalone legendary) | `.url` → `heroic://launch/{runner}/{appId}` |
| `ScanLutrisGames` | `pga.db` (native and Flatpak); installed, non-`.hidden` rows | `.url` → `lutris:rungameid/{id}`; Flatpak builds use a `flatpak run net.lutris.Lutris` `.sh` |
| `ScanItchioGames` | `~/.config/itch/db/butler.db` (same cave/classification rules as Windows) with `~/.config/itch/apps` fallback | `.sh` or `.url` for the `play` action |
| `ScanLinuxDesktopGames` | `~/.local/share/applications`, `/usr/share/applications`, Flatpak/Snap exports; `Categories` contains `Game`, visible apps only | `.sh` from the entry's `Exec` (field codes removed, `Path` preserved) |

## macOS scanners

| Scanner | Data source | Output |
|---|---|---|
| `ScanSteamUnixGames` | `~/Library/Application Support/Steam` + `libraryfolders.vdf` + `appmanifest_*.acf` | `.url` → `steam://rungameid/{appId}` |
| `ScanMacEpicGames` | `~/Library/Application Support/Epic/EpicGamesLauncher/Data/Manifests/*.item` | `.url` to the game's `.app` when present, otherwise the Epic catalog URL |
| `ScanMacGogGames` | `/Applications` and `~/Applications` bundles with `Contents/Resources/goggame-*.info` | `.url` → `file://...app` |
| `ScanMacApplications` | `/Applications`, `~/Applications`, external volumes; `Info.plist` `LSApplicationCategoryType` ends with `games` | `.url` → `file://...app` |
| `ScanItchioGames` | `~/Library/Application Support/itch/db/butler.db` with `apps` fallback | `.sh` or `.url` for the `play` action |
| `ScanCrossOverGames` | `~/Library/Application Support/CrossOver/Bottles`: bottled Steam manifests, Start Menu `.lnk` shortcuts parsed as MS-SHLLINK (`LinkInfo` ANSI/Unicode + `StringData` relative path; directory-only links resolve the best exe inside) with `windata/cxmenu` icons, `cxmenu.conf`, `drive_c/GAMES` fallback | `.sh` → CrossOver `wine --bottle <bottle> <exe>` (bottled Steam uses `steam.exe -applaunch`) |

## Launching Unix shortcuts

`LauncherService` treats `.SH` as a direct launch on Linux/macOS and runs it through `/bin/sh` (inside a
Flatpak it uses `flatpak-spawn --host`). `.url` files are opened with `/usr/bin/open` on macOS and `xdg-open`
on Linux, so `steam://`, `heroic://`, `lutris:`, `file://` and `.app` targets all work. Inside a Flatpak the
opener itself also runs through `flatpak-spawn --host`, otherwise the sandbox's `xdg-open` cannot see the
host's protocol handlers.

## Parity notes vs Playnite 10.65 / PlayniteExtensions 2.2

Playnite's store plugins are not part of the core `Playnite-10.65` snapshot; they live in the
separate `JosefNemec/PlayniteExtensions` repository (`source/Libraries/*`). The scanner rules
above were aligned with those implementations (`SteamLocalService`, `EpicLibrary`,
`GogLibrary`, `BattleNetLibrary`, `RockstarGamesLibrary`, `UplayLibrary`, `ItchioLibrary`,
`HumbleLibrary`, `AmazonGamesLibrary`, etc.) and with the add-ons listed in
`PlayniteAddonDatabase` (`SteamNonSteamImporter`).

Installed-game discovery is at parity for the Windows stores that Playnite's built-in
extensions cover:

| Area | Playnite rule | SimpleLauncher |
|---|---|---|
| Steam | `FullyInstalled` state flag, soundtrack/stale-install rejection, `UserConfig.name` fallback, GoldSrc/Source mods | same, plus non-Steam `shortcuts.vdf` entries |
| Epic | `.item` manifests; DLC, plug-in, engine and incomplete-install filters; catalog launch URL | same |
| GOG | `<id>_is1` uninstall keys, `goggame-<id>.info`, `rootGameId` DLC check, primary play tasks | same |
| Amazon | `GameInstallInfo.sqlite` where `Installed = 1` | same |
| Battle.net | uninstall `--uid=` strings + `product.db` fallback; classic games by executable | same |
| Rockstar | uninstall `uninstall=<titleId>` + title map | same |
| Ubisoft | `HKLM\SOFTWARE\Ubisoft\Launcher\Installs` in both registry views | same |
| Humble | Humble App `config.json` (`installed`/`downloaded`) | same |
| itch.io | butler `caves` + `games` classification (`game`/`tool`), custom install folders | same, read directly from `butler.db` |
| Steam non-Steam | separate `SteamNonSteamImporter` add-on, `shortcuts.vdf` | built in (`ScanSteamShortcuts`) |

Reference snapshots used for the comparison are kept under `References/`: `Playnite-10.65`,
`PlayniteExtensions-2.2`, `PlayniteAddonDatabase-master`, `Marquee-0.37.0`,
`polaris-1.5.0` and `OpenBoxGL-3.0.0`.

Deliberate differences:
- **Account libraries / uninstalled games:** Playnite can connect Steam, Epic, GOG, itch.io,
  Amazon, Battle.net and Xbox accounts and import uninstalled games, playtime and metadata.
  SimpleLauncher only imports locally installed games (a shortcut that cannot launch is not
  useful), so account APIs are out of scope.
- **Microsoft Store / Xbox:** SimpleLauncher uses PowerShell (`Get-StartApps`/`Get-AppxPackage`)
  plus the game-classification API; Playnite's Xbox plugin uses the Xbox account/title-history
  APIs and Windows Store package metadata.
- **Linux/macOS:** Playnite is Windows-only; those scanners are SimpleLauncher-specific
  implementations compared against OpenBoxGL, Polaris and Marquee instead.
- **Launch strategy:** Playnite plugins can install, uninstall, update and track playtime;
  SimpleLauncher creates a launch shortcut and delegates the rest to the storefront client.
- **itch.io caves without a manifest:** the butler database is used for discovery, but the
  shortcut still runs the `play` action from the game's `.itch.toml`. Playnite delegates the
  launch to butler (prerequisites, sandbox and DRM), so a cave that has no manifest is found
  here but cannot be shortcutted.

## Icon extraction

`IconExtractor` (`Services\GameScan\IconExtractor.cs`): P/Invoke icon extraction → PNG files for store-game shortcuts (used when the cover API has no image). The PNG is saved to a temporary file and moved into place with retries; a GDI+ refusal or a protected image folder is logged at Information so it never becomes a bug report.

## Related docs

- [01 — Overview](01-overview.md) (feature list)
- [07 — Core Services](07-core-services.md)
- [manual-tests.md](manual-tests.md) §9 - manual verification checklist for the scanners
