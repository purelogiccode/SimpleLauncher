# 10 — Game Scanning

> Automatic detection of games from modern PC storefronts.
> Related: [07 — Core Services](07-core-services.md) · [11 — Bundled Tools](11-bundled-tools.md)

**Platform note:** storefront scanning reads the Windows registry and storefront install databases, so it only
works on Windows. On Linux/macOS the Avalonia app returns an empty result, hides the **Scan for Microsoft Windows
games** menu item, and skips the first-run scan (it goes straight to the first-run wizard's Add System step); the click handler and
the scanners are guarded too, so even a programmatic invocation is a no-op (LB-22). A Linux-native game
scanner would be a separate engine.

## Orchestration (`GameScannerService`)

`SimpleLauncher.Avalonia\Services\GameScan\GameScannerService.cs`

- `ScanForStoreGamesAsync` (`:77-97`): computes the **"Microsoft Windows"** paths (`roms\Microsoft Windows` + images; `FileFormatsToSearch = url, lnk, bat`; existing system paths reused - `:99-170`), then runs **all scanners in parallel** (`Task.WhenAll`, `:87-89`). The system entry is saved **only when at least one game shortcut was created** (2026-11-19 fix): an empty scan leaves the configuration empty so the first-run wizard can start; previously the empty system was saved before scanning, which made the first-run prompt unreachable on Windows.
- `IgnoredGameNames` (`:28-41`): Steamworks Common Redistributables, Unreal Engine, Fab UE Plugin, Quixel Bridge, DirectX, Google Earth VR, Spacewar, PC Health Check, Rockstar Games Launcher, Battle.net, Ubisoft Connect.
- **Image handling:** `TryDownloadImageFromApiAsync` (`:180-258`, `GameImageClient`, 2 attempts with 5 s retry), `FindAndSaveGameImageAsync` (`:269-293`), `ExtractIconFromGameFolderAsync` (`:303-332`), `FindMainExecutable` heuristics (`:334-379`: name match → contains → largest non-setup/launcher/unins exe), `TryGetExeFiles` (`:381-399`, returns null instead of throwing when the folder vanished between the `Directory.Exists` check and enumeration — Microsoft Store `WindowsApps` race).
- **Interface:** `IGamePlatformScanner.ScanAsync(GameScannerService, ILogger, windowsRomsPath, windowsImagesPath, ignoredGameNames)` — single method, one class per storefront.
- **Shared registry reader:** `UninstallRegistryReader` mirrors Playnite's `Programs.GetUnistallProgramsList`: HKLM and HKCU, 64-bit and 32-bit views. GOG, Battle.net, Rockstar and EA use it so per-user and 64-bit-only installs are not missed.
- **Shared name normalization:** `StoreGameName.RemoveTrademarks` strips `™`/`®`/`©` before a store name becomes a shortcut file name.

## The 11 scanners (`Services\GameScan\`)

| Scanner | Data source | Output |
|---|---|---|
| `ScanAmazonGames` | SQLite `%LOCALAPPDATA%\Amazon Games\Data\Games\Sql\GameInstallInfo.sqlite` (read-only) | `.url` → `amazon-games://play/{id}` |
| `ScanBattleNetGames` | registry uninstall keys (HKLM/HKCU, both views) + `%PROGRAMDATA%\Battle.net\Agent\product.db` fallback; `BNetAppDef` InternalId→ProductId map | `.url` → `battlenet://{ProductId}`; classics get `.bat` launching the exe |
| `ScanEaGames` | registry `Electronic Arts\EA Core\Installed Games` (HKLM/HKCU, both views) + game-classification API (`GameClassificationClient` → `api/GameIdentification/IsAGame`, same as Microsoft Store) | `.url` → `origin2://game/launch?offerIds={contentId}` (only confirmed games) |
| `ScanEpicGames` | `Manifests\*.item` (source of truth; display name, categories, catalog IDs, launch exe) with `LauncherInstalled.dat` used only to repair stale install locations; filters DLC/plugins/engines | `.url` → `com.epicgames.launcher://apps/{namespace}%3A{catalogItemId}%3A{app}?action=launch&silent=true` (app-only fallback) |
| `ScanGogGames` | registry uninstall keys (Publisher `GOG.com`, HKLM/HKCU); DLC via `goggame-{id}.info` `RootGameId`; requires a primary play task | `.bat` for a primary `FileTask` (arguments + working directory) or `.url` for a primary `URLTask` |
| `ScanHumbleGames` | JSON `%APPDATA%\Humble App\config.json` → `game-collection-4` | `.url` → `humble://launch/{machineName}` |
| `ScanItchioGames` | itch `apps` folder + `.itch.toml` `[[actions]]`; prefers the action named `play`, preserves `args`, supports URL actions | `.bat` or `.url` for the play action |
| `ScanMicrosoftStoreGames` | PowerShell `Get-StartApps`/`Get-AppxPackage` (30 s timeout) + game-classification API; logo extraction | `.bat` → `start "" "shell:AppsFolder\{AppId}"` |
| `ScanRockstarGames` | registry uninstall regex (HKLM/HKCU, both views) + `RockstarGameDef` TitleId map | `.url` → `rockstargames://launch/{titleId}` |
| `ScanSteamGames` | registry SteamPath + `libraryfolders.vdf` (numeric library keys) + `appmanifest_*.acf`; requires `StateFlags` `FullyInstalled`, skips soundtracks/stale installs; GoldSrc `liblist.gam` and Source `gameinfo.txt` mods from the Steam registry paths | `.url` → `steam://run/{appId}`; mods `steam://run/{baseAppId}//-game "{mod}"`; copies Steam artwork |
| `ScanUplayGames` | registry `HKLM\SOFTWARE\Ubisoft\Launcher\Installs` (32 & 64-bit views) | `.url` → `uplay://launch/{gameId}` |

## Parity notes vs Playnite 10.65

Playnite's store plugins are not part of the core `Playnite-10.65` snapshot; they live in the
separate `JosefNemec/PlayniteExtensions` repository (`source/Libraries/*`). The scanner rules
above were aligned with those implementations (`SteamLocalService`, `EpicLibrary`,
`GogLibrary`, `BattleNetLibrary`, `RockstarGamesLibrary`, `ItchioLibrary`, etc.).

Known remaining differences:

- **Microsoft Store / Xbox:** SimpleLauncher uses PowerShell (`Get-StartApps`/`Get-AppxPackage`)
  plus the game-classification API; Playnite's Xbox plugin uses the Xbox account/title-history
  APIs and Windows Store package metadata.
- **itch.io:** SimpleLauncher scans `%APPDATA%\itch\apps` and `.itch.toml`; Playnite's butler
  daemon reads the install database, so itch games installed to a custom location (or classified
  as tools/assets) are not covered yet.

## Icon extraction

`IconExtractor` (`Services\GameScan\IconExtractor.cs`): P/Invoke icon extraction → PNG files for store-game shortcuts (used when the cover API has no image).

## Related docs

- [01 — Overview](01-overview.md) (feature list)
- [07 — Core Services](07-core-services.md)
- [ManualTests.md](manual-tests.md) §9 — manual verification checklist for the scanners
