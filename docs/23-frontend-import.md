# 23 - Frontend Import

> Import an existing LaunchBox, ES-DE or Playnite library into Simple Launcher.
> Menu: **Edit System → Import Library**. The source frontend is never modified.

## What is imported

| Data | Imported? | Notes |
|---|---|---|
| Systems / platforms | Yes | Source platform names are mapped to Simple Launcher's canonical names through the same alias table as the emulator help (`nes` → `Nintendo NES`, `Super Nintendo` → `Nintendo SNES`, etc.). Unknown names are kept as-is. |
| ROM folders | Yes | Distinct parent folders of the imported games, merged with the existing system folders. Only folders that exist on this machine are added. |
| File formats to search | Yes | Derived from the imported game extensions and merged with the target system's configured formats. |
| Box art | Yes (optional) | Copied into `images\<system>\<game file name>.<ext>`. Existing files are never overwritten. |
| Favorites | Yes (optional) | Added through the favorites manager; the import is idempotent. |
| Play count / play time / last played | Yes (optional) | Merged with `max` semantics into the play-history database, so re-importing does not inflate totals. |
| Descriptions, genres, release dates, developer/publisher | Read but not persisted | Simple Launcher's game model has no metadata store yet; the values are kept in the import model for future metadata work. |
| Videos, manuals, backgrounds, logos | No | Source paths are available in the readers for future work; this release imports covers only. |
| Emulators | No | New systems have no emulator. Configure one through **Edit System** before launching. |

## Source layouts

### LaunchBox 14.x (Windows)

Select the LaunchBox root folder (the folder containing `Data` and `Images`), its `Data`
folder, or `Data\Platforms` directly.

- Games: `Data\Platforms\<Platform>.xml` (the reader also accepts the older `Data\Games` layout).
- Platform list: `Data\Platforms.xml` (`<Platform><Name>`).
- Application paths: absolute, or relative to the LaunchBox root (`Games\NES\Game.nes`,
  `..\..\ROMs\NES\Game.nes`).
- Box art: `Images\<Platform>\Box - Front\[<Region>\]<Game Title>[-NN].<ext>`, with
  `Box - Front - Reconstructed` and `Fanart - Box - Front` as fallbacks. Region subfolders are
  searched recursively.
- User data: `<Game>` elements `Favorite`, `PlayCount`, `PlayTime` (seconds) and
  `LastPlayedDate`.

### ES-DE 3.5+

Select the ES-DE configuration folder (`%USERPROFILE%\ES-DE`), its `gamelists` folder, or a
folder containing `ES-DE\gamelists`.

- Gamelists: `gamelists\<system>\gamelist.xml` (`<game>` and `<folder>` entries).
- Settings: `settings\es_settings.xml`; the reader uses `ROMDirectory` and `MediaDirectory`.
  With no setting, ES-DE's defaults are `%USERPROFILE%\ROMs` and
  `%USERPROFILE%\ES-DE\downloaded_media`.
- `<path>` values beginning with `./` are resolved against the system ROM folder
  (`ROMDirectory\<system>`); absolute paths are used as-is.
- Media is matched by ROM file stem, not by `<image>` tags (ES-DE 2.0+ ignores those):
  `downloaded_media\<system>\<covers|3dboxes|miximages|screenshots|titlescreens|fanart|marquees|backcovers>\...\<stem>.<ext>`.
  Legacy `<image>`/`<thumbnail>` values are still honored when present.
- `favorite`, `playcount`, `playtime` (seconds) and `lastplayed` are imported.

### Playnite 10.x (Windows)

Select `%AppData%\Playnite` or its `library` folder. **Close Playnite first** — Playnite opens
its LiteDB files with an exclusive lock.

- Games: `library\games.db`, LiteDB collection `Game`.
- Platforms: `library\platforms.db`, collection `Platform`; `PlatformIds` are resolved to names.
- ROMs: `Roms[].Path`; only games with a ROM path are imported. Relative paths resolve against
  the Playnite library folder (portable installs). Installed PC store games are skipped because
  Simple Launcher already scans those stores directly.
- Cover: `CoverImage` resolved under `library\files\<game id>\...`.
- `Favorite`, `Playtime` (seconds), `PlayCount`, `LastActivity`/`Added` are imported.
- Playnite stores its databases in LiteDB 4 (v7 file format), which LiteDB 5 cannot open in
  place. The reader copies `games.db`/`platforms.db` to
  `%TEMP%\SimpleLauncher\PlayniteImport\<guid>`, opens the copies with LiteDB's supported
  v4-to-v5 upgrade, and deletes the temporary folder afterwards. Playnite's own files are never
  modified; the copy is read with a `FileShare.None` source handle, so an open Playnite instance
  still produces the "close Playnite" error.
- Only `BsonDocument` values are inspected; the reader never uses LiteDB's `_type` object
  deserialization. A 20,000-game / 28 MB library upgrades and scans in roughly 1.5 seconds.

## Merge and idempotency rules

- A system that already exists keeps its emulators, image folder, `GroupByFolder`,
  `DisableRecursiveSearch` and `ExtractFileBeforeLaunch` settings. Only missing ROM folders and
  file formats are added.
- Favorites and play history match on bare file name + system (favorites) or full path + system
  (history). Re-importing the same library does not duplicate entries.
- New systems get `SystemImageFolder = %BASEFOLDER%/images/<SystemName>`; covers are copied
  there. Existing covers are preserved.
- Imported systems with no emulator are reported in the result warnings; configure them before
  launching.

## Implementation

- Neutral reader model: `SimpleLauncher.Core\Services\FrontendImport\FrontendImportModels.cs`
- Readers: `LaunchBoxImportReader`, `EsDeImportReader`, `PlayniteImportReader`
- Coordinator and merge logic: `SimpleLauncher.Avalonia\Services\FrontendImport\FrontendImportService.cs`
- UI: `SimpleLauncher.Avalonia\ImportLibraryWindow.axaml` / `.axaml.cs`, opened from
  **Edit System → Import Library** in `MainWindow.axaml`.
- Tests: `FrontendXmlImportReaderTests`, `PlayniteImportReaderTests`,
  `FrontendImportServiceTests`.

## Limitations

- No source metadata (description/genre/release date) is stored yet.
- No videos, manuals, backgrounds or clear logos.
- Playnite PC store games without ROM paths are not imported.
- A disconnected drive still yields favorites/history paths, but no ROM folder is added until
  the drive is available and the import is repeated.
