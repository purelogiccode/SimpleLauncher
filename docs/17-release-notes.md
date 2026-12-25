# 17 — Release Notes

> Condensed changelog. The canonical, fully detailed file is `SharedAssets\WhatsNew.md` (shown in-app via **Help → Update History**).

## 5.9.8 - 2026-12-25

- **Startup UI affinity and shutdown**: the post-window startup sequence runs on the UI thread again and observes the shutdown token between phases and in the silent update check, preventing cross-thread UI access and work scheduled after shutdown.
- **Mount/extraction safety**: ISO cleanup only dismounts after a mount command actually started (a marker prevents touching pre-existing mounts on failed mounts); FUSE/XISO/CHD cancellation waits and cleanup are hardened; CHD/PBP conversion and direct/DOSBox/Commander Genius/ZIP-extracted/ScummVM paths honor cancellation; ScummVM output buffers are thread-safe; ZIP traversal validation rejects all-dot/space segments; 7za fallback cleanup preserves pre-existing destination files.
- **Persistence safety**: legacy saves retry with backoff before portable LocalAppData fallback; credential-protection failures abort saves without overwriting stored secrets; valid databases that fail to load suppress manager saves so empty snapshots cannot wipe favorites/history; SQLite classification distinguishes expected environment codes from schema/SQL defects; partial settings imports preserve missing keys; failed system deletes show an error and never claim success; the Azahar probe creates no folders; the legacy migrator serializes per database path.
- **Expected-condition reporting**: RA non-success/Unauthorized responses, RetroArch special-character permission failures, missing extraction inputs/files, store-classification status/JSON errors, malformed update metadata (app and updater), missing Stats config, storefront locked/missing-DB conditions and browser/folder-open failures log at Information/Debug so they stay out of bug reports; genuine unexpected exceptions stay errors. Storefront scans isolate per-game failures.
- **RetroAchievements/UI**: superseded RA loads keep new state/overlay ownership and cancel hash/filter work; search/filter/view flags clear on navigation without scheduling debounced reloads; the screenshot window-selection dialog returns success and download temp-folder prompts open the folder; Easy Mode/image-pack operation gates are operation-id scoped; Games Per Page repaginates in place; Edit System cancels skip reloads and delete confirms are separated; expected image/global-stats IO and viewer cancellation stay quiet.
- **Platform path handling**: macOS's default case-insensitive filesystem is respected by platform capabilities, path containment, archive extraction/scan traversal checks, legacy migration path serialization, storefront folder deduplication and updater path containment checks.
- **Docs/tests**: refreshed architecture, Core services, UI, logging, testing and project docs; 3,377 fast tests and 11 slow tests (new regression coverage for all fixes above). CHDSharp updated to 1.7.10.

## 5.9.7 - 2026-12-09

- **Settings database resilience**: a bundled SQLite library (`e_sqlite3`) blocked by an application-control policy or antivirus (or missing from the install) is detected once and logged at Information instead of reported as a bug (bugs 71022-71040). The unified database is skipped for the session and settings, systems, favorites and play history fall back to the legacy `settings.xml`/`system.xml`/`.dat` files, so nothing is lost while the policy blocks the library; the migration leaves the legacy files untouched for the next launch.
- **Dependencies**: Meziantou.Analyzer 3.0.346, Microsoft.NET.Test.Sdk 18.13.0, CHDSharp 1.7.4, Microsoft.Extensions.Http.Resilience 11.1.0.
- **Tests**: 3,077 fast tests and 11 slow tests, including the blocked-native-library fallback and the wrapped-exception classifier.

## 5.9.6 - 2026-12-08

- **ES-DE import**: the real flat `es_settings.xml` layout is parsed (custom ROM/media folders and `ShowHiddenGames`), name-less gamelist entries derive their title from the ROM stem, `0`/`19700101T000000` count as never played, hidden games follow the setting, the ROM-root and legacy per-system gamelist layouts work, `custom_systems\es_systems.xml` contributes ROM paths/extensions, a missing `<image>` falls back to `<thumbnail>`, duplicates are merged and short system ids (`gb`, `gba`, `gc`, `megadrive`, `sfc`, ...) map to canonical systems.
- **Playnite import**: only `LastActivity` is used for last-played, hidden games are skipped, renamed platforms map through `Platform.SpecificationId`, `{InstallDir}`/`{PlayniteDir}` ROM paths are expanded and resource/web covers are ignored. `Added` no longer fabricates play-history entries.
- **Reliability**: macOS `.url`/Linux `.sh` shortcut launches work again (#70992), F8 screenshots fall back to the per-user data folder instead of failing with GDI+ "generic error" (#70978-#70990), and expected user conditions plus Avalonia-internal unobserved exceptions are logged at Information instead of being reported as bugs (#70967-#70991).
- **Tests**: 3,071 fast tests and 11 slow tests, including new import edge cases, first-run/search logic, all emulator settings classes, PCSX2/RPCS3 injection, JSON persistence, store shortcuts, the Battle.net `product.db` reader, FUSE helpers and log paths; the headless Avalonia test host no longer races the xUnit threads.
- **Dependencies**: LiteDB 5.0.21, SourceGear.sqlite3 3.55.0, Microsoft.Extensions/Data.Sqlite 11.0.1, System.Drawing.Common/ProtectedData 11.0.1, NetAnalyzers 11.0.101, Microsoft.NET.Test.Sdk 18.12.1.

## 5.9.5 - 2026-12-07

- **Library import**: **Edit System → Import Library** reads LaunchBox 14, ES-DE 3.5 and Playnite 10 libraries. It creates systems, adds ROM folders and file formats and imports box art, favorites, play counts, play time and last-played dates. Existing emulators and flags are preserved, covers are never overwritten, re-importing is idempotent and the source frontend is never modified.
- **Playnite 10**: read directly from `library\games.db`/`platforms.db` (close Playnite first). The reader upgrades a temporary LiteDB v4 copy, deletes it afterwards and resolves relative ROM paths against the library folder.
- **PS3 archives**: wrapped `PS3_GAME` folders are found through a breadth-first mount walk with a 20-second readiness retry, and an archive that contains a PS3 disc image launches its nested `.iso` with RPCS3 (bugs 70910-70916).
- **Store scanning**: shortcuts, covers, Steam artwork and extracted icons are written through a temp file plus a retrying move, so antivirus, cloud sync or overlapping scans cannot fail a scan with "used by another process" or GDI+ "generic error" (bugs 70960-70964). Concurrent scans share one run and locked files are logged at Information.
- **Security**: LiteDB 4.1.4 (CVE-2022-23535, `GHSA-3x49-g6rc-c284`) is replaced by LiteDB 5.0.13; the NuGet audit suppression is gone and no vulnerable packages remain.
- **Localization**: the Import Library window is translated into all 18 languages.
- **Tests**: 2,686 Avalonia fast tests and 11 slow tests; Debug/Release warning-free and InspectCode clean.

## 5.9.4 - 2026-12-06

- **Library performance**: group-by-folder classification no longer probes every entry, cards build in parallel and fuzzy cover matches are cached. A 43.9k-entry MAME set that spent minutes on the loading overlay loads in about 2.6 seconds. The game grid is virtualized, covers decode off the UI thread through a shared byte-budgeted cache, and fuzzy matching only runs for the selected system.
- **Microsoft Store scanning**: matches Playnite's XboxLibrary by enumerating every Store package, reading `AppxManifest.xml` for the app id/logo/name, resolving `ms-resource` names (including bare `ms-resource:Name` values), keeping logo scale variants and preferring local package art (bug #70892). Lutris native and Flatpak databases now scope their IDs independently, and the Store script tolerates quoted AppIDs.
- **DOSBox Pure**: `.zip`/`.dosz` games are passed through without extraction so Pure keeps per-content saves, states and auto-start mappings - including a ZIP with its own `dosbox.conf` (set Pure's `Loading of dosbox.conf` to "Try 'dosbox.conf' in the loaded content"), RetroArch when the `dosbox_pure` core is selected with `-L`, and even when Easy Mode's `ExtractFileBeforeLaunch` flag is set; classic DOSBox variants still extract.
- **Reliability**: an unreadable settings database is left untouched and saves are suppressed for the session; failed solid-archive extraction keeps pre-existing files; 7-Zip output is drained; timestamp failures no longer abort extraction (bug #70890); truncated downloads delete partial files and UNC `%TEMP%` works; watcher batches refresh every affected system and recover from buffer overflows; cover indexes, replaced covers and detached remote images refresh correctly; legacy favorites are attributed to their system on first load; null-safe favorites/history renames (bug #68900); background scans raise message boxes on the UI thread (bug #70837).
- **UI**: navigation rail and toolbar use vector Material Design icons that follow the theme and accent colors.
- **Tools and tests**: SimpleXisoDrive 1.8.0 for Win/Linux x64/ARM64 (CHDMounter 1.4.0, RetroAchievementsSharp 1.1.1, SimpleZipDrive 3.1.3 and 7-Zip 26.06 already current); WPF test projects removed after porting shared-Core coverage, leaving 2,672 Avalonia fast tests and 11 slow tests; GitHub Actions pinned to commit SHAs.
- **Dependencies**: Avalonia 12.2.1, SharpCompress 1.0.0, MessagePack 4.0.0, NAudio.Wasapi 22.0.0, Serilog 4.4.2 (+ sinks), YamlDotNet 18.1.1, Meziantou.Analyzer 3.0.344.

## 5.9.3 - 2026-11-29

- **First-run dialog crash**: the first-run wizard no longer fails with "Cannot show window with non-visible owner" when the main window was minimized to the tray (or closed) while the store scan was running. The wizard opens as an independent window and the onboarding flow completes; the post-update update-history window uses the same handling (bug #70742).

## 5.9.2 - 2026-11-29

- **Linux and macOS store scanning**: Steam (native/Flatpak, non-Steam shortcuts included), Heroic (Epic/GOG/Amazon), Lutris, itch.io and `.desktop` games on Linux; Steam, Epic, GOG, itch.io, native `.app` bundles and CrossOver bottles on macOS. Shortcuts are `.url` (store protocols) or `.sh` (direct commands) and launch through `flatpak-spawn` when the app is sandboxed.
- **Windows scanning aligned with Playnite 10.65**: HKCU/HKLM and both registry views, Steam `FullyInstalled`/soundtrack filtering, Epic manifests with catalog URLs and DLC filters, GOG primary play tasks with arguments/working directory, Battle.net product IDs plus `product.db`, and store-specific fixes for Amazon, EA, Rockstar, Ubisoft, Humble and itch.io.
- **itch.io and Steam extras**: installed caves are read directly from `butler.db` (custom install folders and game/tool classification), `shortcuts.vdf` non-Steam shortcuts use the 64-bit `rungameid` composition, and CrossOver scans Start Menu `.lnk` shortcuts (real `LinkInfo`/relative-path parsing) with their icons.
- **Scan robustness**: each scanner runs isolated on the thread pool (one corrupt store database no longer discards the others' games or blocks the window), Steam Linux Runtime/Proton/redistributable packages and the anonymous `userdata/0` are skipped, and Battle.net picks the longest internal id so `w1r`/`w2r` remasters no longer resolve to the classic product ids.
- **Faster startup**: all-system ROM counts and 80+ filesystem watchers wait for the first system; the system grid uses flat cards without shadows/fade, and icons decode after the first frame (about 2.2 s → 1.5 s warm on an 85-system library).
- **Read-only installs**: default system folders move to the per-user data folder on AppImage/Flatpak/macOS `.app`, the bundled `RetroAchievements.dat` is loaded (a newer per-user copy still wins), a missing/empty database stays at Information, and the context-menu image/video/manual/walkthrough lookups use the same per-user content folder.
- **Launch and dialog fixes**: DuckStation permission failures keep launching with default settings, emulator output is bounded to 64 KB per stream (Xenia OOM), message boxes open without a hidden owner, gamepad navigation reaches the active dialog on Linux/macOS, and `.sh` shortcut paths with quotes launch correctly.
- **Diagnostics**: shared `SimpleLauncher.Diagnostics` project for the bug-report sink, log paths and OS details; Avalonia is the canonical version source (5.9.2).
- **Packaging**: Windows ZIP + setup (x64/ARM64), Linux ZIP/tar.gz/AppImage/Flatpak (x64/ARM64), macOS arm64 DMG; Serilog 4.4.1, SharpCompress 0.50.12, SkiaSharp 4.158.0, winget schema 1.28.0.

## 5.9.1 - 2026-11-23

- **Cover catalog transparency**: derivatives are now PNG with alpha preserved instead of JPEG flattened onto white. The client saves the catalog extension (`.png`) and repairs a legacy white `.jpg` by adding the transparent PNG beside it.
- **Post-download refresh**: Download Missing Covers now reloads only the selected system, preserves its letter filter/page, and releases superseded scans from the loading overlay immediately.
- **Repository layout**: the WPF reference moved to `SimpleLauncher.Wpf.Reference.sln`; `SimpleLauncher.sln` and CI are Avalonia-first.

## 5.9.0 - 2026-11-22

- **Release bundles**: Windows x64/ARM64 portable ZIP + per-user installer; Linux x64/ARM64 portable ZIP/tar.gz + self-contained AppImage + Flatpak; macOS Apple Silicon (arm64) unsigned DMG.
- **Smaller bundle**: only the runtime helpers are shipped now - CHDMounter 1.4.0, RetroAchievementsSharp 1.1.1, SimpleXisoDrive 1.6.0, SimpleZipDrive 3.1.3 (with 7-Zip 26.06) and the 7-Zip 26.06 fallback, for Windows and Linux on x64/ARM64 (roughly half the previous download size). CHDMounter and SimpleXisoDrive target .NET 10 but are started with `DOTNET_ROLL_FORWARD=LatestMajor`, so the .NET 11 runtime the app already requires is enough. The optional GUI apps (CHDStudio, XISOStudio, RVZStudio, Batch Convert to Compressed File, Find Rom Cover, Retro Game Cover Downloader, ROM Validator and the Create Batch Files tools) and the Tools menu are gone; their old folders are removed on upgrade.
- **Games load on system selection**: choosing a system now displays its complete game list immediately instead of leaving the configuration summary on screen until **All** is clicked. The summary remains available from the status-bar info button. The previous grid is cleared before each new view load, so cards from another system no longer show through the loading overlay.
- **Missing-cover download**: **Edit System → Download Missing Covers** checks the selected system locally and fetches only the missing art from the project's own R2 catalog (80 systems, 121,812 covers). Existing covers are never replaced; the batch reports progress and can be cancelled.
- **Avalonia-only Windows release**: the Windows ZIP/installer now ship the Avalonia app as `SimpleLauncher.exe`. The WPF project remains in the source tree as the reference implementation in the separate `SimpleLauncher.Wpf.Reference.sln` but is no longer in the main solution, built by CI or bundled. The updater migrates old WPF and `SimpleLauncher.Avalonia.exe` installs to the new executable in place.
- **Per-user Windows installer**: `SimpleLauncher-{version}-win-{x64,arm64}-setup.exe` installs under `%LocalAppData%\SimpleLauncher`, adds a Start Menu shortcut and downloads the .NET 11 runtime only when it is missing. The app install itself never requests elevation; uninstalling keeps settings, game lists and media.
- **Tooltips on every control**: interactive controls now show their accessible name/help text as a tooltip, in both the Avalonia app and the WPF reference, without duplicating strings across the views.
- **Cleaner bug reports**: all logging goes through Serilog; Warning+ events are sent to the bug-report API with the complete environment block (including the Windows/Linux/macOS version), the full inner-exception chain and API-safe truncation. The updater's duplicate bug-report client and the custom XML-tool log file were removed.
- **Protected-folder installs**: downloading an emulator into a non-writable folder (for example `Program Files`) now shows the "move to a writable folder" guidance and is logged at Information, so it no longer files a bug report. Missing audio assets and the localized system-card help text were hardened the same way.
- **Packaging fixes**: the Windows installer now bootstraps the smaller .NET 11 base runtime (the app does not need the Desktop Runtime); AppImage/Flatpak always keep user data in the XDG folder, including `--appimage-extract-and-run`; and the release workflow verifies the Windows PE architecture, archives, AppImages, Flatpaks and DMG before publishing.
- **First-run wizard**: when no systems are configured, the app shows Welcome → Add System → Finish with Back/Next/Skip, step progress, the Easy Mode downloads (with Stop) and a dismissible error banner. The old Yes/No prompt + separate Easy Mode window is gone.
- **Linux leaves beta**: x64 and ARM64 are supported release targets.
- **New Linux bundles**: self-contained AppImage (`SimpleLauncher-{version}-linux-{x64,arm64}.AppImage`), Flatpak (`SimpleLauncher-{version}-linux-{x64,arm64}.flatpak`) and a portable `release_{version}_linux-{x64,arm64}.tar.gz` next to the existing ZIP. The AppImage and Flatpak carry the .NET runtime; the portable formats still require .NET 11.
- **Package-aware updates**: AppImages download and replace the outer file, Flatpak installs defer to the software center (repository installs) or a reinstall of the newer bundle (direct `.flatpak`), and portable ZIP/tarball installs keep the existing Updater. Flatpak emulators run on the host through `flatpak-spawn`, and the sandbox uses the extraction/conversion fallbacks instead of FUSE mounts.
- **Read-only installs**: AppImage and Flatpak no longer trigger the "move to a writable folder" warning; user data stays in the XDG folder (Flatpak uses `~/.var/app/com.purelogiccode.SimpleLauncher/data/SimpleLauncher`).
- **Planned for the next cycle (not in this release)**: native Debian/Ubuntu/Mint `.deb` and Fedora/RHEL/openSUSE `.rpm` packages for x64/ARM64, alongside the existing Windows ZIP/setup, macOS DMG, AppImage, Flatpak and tar.gz. Matrix and implementation checklist: [21 - Release Artifacts](21-release-artifacts.md).

## 5.8.4 - 2026-10-20

- **RetroAchievements stability**: HTML challenge, rate-limit and maintenance responses are treated as expected external conditions and logged at Information, so they no longer generate bug reports (bugs #68823–#68828).
- **Updater**: the bootstrapper clears the read-only attribute before overwriting files such as `LICENSE.txt`; access-denied and file-in-use conditions are logged at Information with actionable guidance (bug #68830).
- **Dependencies**: Meziantou.Analyzer 3.0.315 and SharpCompress 0.50.7.
- **Packaging**: Windows and Linux bundles rebuilt as 5.8.4 (framework-dependent single-file, documents included).

## 5.8.3 — 2026-10-20

- **Avalonia game ordering fixed**: opening a system and clicking **All** (or any letter) now applies the configured File Name / Machine Description order before rendering. The scan previously showed the raw directory-enumeration order; it now matches WPF.

## 5.8.2 — 2026-10-20

- **Avalonia system loading fixed**: selecting a system no longer leaves the "Loading system..." overlay stuck. The game-card template used runtime type casts (`((vm:MainViewModel)DataContext)...`) that Avalonia cannot resolve inside deferred templates, so realizing the first card threw on the UI thread; the bindings now use `DataContext.Property` and the game grid renders normally. The same unsafe cast was removed from the image-pack download window.
- **Guard test**: XAML binding paths using runtime type casts now fail the Avalonia test suite.
- **Packaging**: Windows and Linux bundles rebuilt as 5.8.2 (framework-dependent single-file, documents included).

## 5.8.1 — 2026-10-19

- **Faster Avalonia startup**: the system-selection grid is shown before the ROM folders are scanned; sidebar count badges refresh in the background and system icons resolve synchronously with a short directory cache.
- **Shutdown deadlock**: exiting while a RetroAchievements hash scan was running no longer leaves the process alive — the shutdown wait resumes on the thread pool instead of the blocked UI thread.
- **Single-instance guard**: the shared named mutex is created and owned only by the instance allowed to run, and released only by its owner, so simultaneous WPF/Avalonia launches no longer abandon it or throw `ApplicationException` on exit (#68430).
- **Updater hardening**: interrupted `.updbak` swaps are recovered only for the staged payload's own destinations (never by scanning the install drive), read-only files are replaced and transient access denials retried, archive-viewer temp folders are refused with extract-first guidance, restart access-denied is treated as an expected condition, and a closed updater window falls back to an ownerless dialog (#68272–#68441).
- **XISO mount diagnostics**: SimpleXisoDrive stdout/stderr and its exit code are captured (thread-safely) and reported at Information level, so unsupported images and missing drivers no longer generate duplicate bug reports (#68434–#68437).
- **Avalonia launcher**: launch exceptions are classified before logging, keeping elevation-required, UAC-cancel and invalid-executable conditions out of bug reports (#68419).
- **Code quality**: third InspectCode cleanup batch (unused dependencies/parameters removed, design-time types and typed binding paths in XAML, field-backed properties, ISO9660 root-record validation tightened); builds remain at zero warnings.
- **Dependencies**: Meziantou.Analyzer 3.0.314, NAudio 3.3.0, SharpCompress 0.50.6, CHDSharp 1.5.0, Markdown.Avalonia 12.0.2, Microsoft.Extensions.Http.Resilience 10.11.0.
- **Packaging**: every release and updater ZIP now carries `LICENSE.txt`, `README.md` and `WhatsNew.md`; the apps remain single-file framework-dependent builds (the .NET 10 runtime is required and never embedded).
- **CI & docs**: CI now builds Debug **and** Release with `-warnaserror`, compiles the Linux updater, and a four-RID packaging dry run verifies the zips and Linux executable bits; the Pages site and wiki share one side menu and the dark/light theme.
- **Tests**: 2208 WPF + 704 Avalonia fast tests; 83 WPF + 11 Avalonia slow tests.

## 5.8.0 — 2026-10-14

- **Unified Windows release**: one zip ships `SimpleLauncher.exe` (WPF) and `SimpleLauncher.Avalonia.exe` (Avalonia) side by side with a single shared `Updater.exe` that relaunches whichever app started it; single-instance guard shared across both apps.
- **Unified SQLite settings database** (`settings.dat`, WPF + Avalonia): favorites, play history, app/emulator settings, per-system play times and system configs in one store; automatic legacy migration (`settings.xml`, `system.xml`, `favorites.dat`, `playhistory.dat`) with verification + `.bak` shelving, merge into an existing database, read-only recovery, and cross-app rename/delete consistency.
- **WPF top-bar card-size slider** for game thumbnails (debounced, synced with the menu and Ctrl+wheel).
- **Shared localization packs**: one JSON pack set (18 languages, 2671 keys) in `SimpleLauncher.Core\Localization`; WPF embeds them, Avalonia embeds them in the assembly; old `strings.*.xaml` packs removed; Avalonia message boxes fully localized.
- **Xbox containers via SimpleXisoDrive**: xemu and Cxbx-Reloaded open Xbox games in `.iso`/`.xiso`/`.cso`/`.zar` — and Xbox-ISO `.chd` (SimpleXisoDrive preferred, CHDMounter fallback) — on Windows (Dokan) and Linux (FUSE 3); xemu receives the virtual `image.iso`, Cxbx the mounted `default.xbe`.
- **Linux FUSE mounting**: ZIP/7Z/RAR launches mount through SimpleZipDrive 3.1.1 and Xbox images through SimpleXisoDrive 1.5.0 instead of extracting to temp; CHDMounter is cross-platform; extraction/conversion remain automatic fallbacks.
- **RetroAchievements hashing**: batch scans use the bundled CLI's positional interface with resume-after-failure (`CurrentHashVersion = 2`; existing caches recalculate automatically), system classification follows the CLI's console switch, and hash-support decisions are resolved once per system instead of once per game card (no more thousands of log lines on PS3 libraries).
- **Avalonia parity fixes**: letter buttons reload the complete library after filtered views; system-icon zoom (Ctrl+wheel / buttons, 50/100/150 px, persisted); Favorites/Play History/Global Search hide the top system bar; Global Statistics buttons auto-size to the localized text; Edit System no longer claims a missing legacy `system.xml`.
- **Updater**: the Avalonia updater's OK/Yes/No dialogs now close on click so the update flow resumes; single-file emulator downloads install directly; cancelled downloads delete partial files and stalled transfers retry.
- **Reliability/security hardening**: Zip-Slip fail-closed extraction without wiping destination folders, partial-file cleanup, download cancel/path sanitization, updater staged-swap rollback, launch gating + invalid executable handling, gamepad/hash-pipe deadlocks, shutdown/tray-icon stall, play-history locking, RA account/system/hash hardening.
- **Avalonia fixes**: Edit System help rendering, system-selection status bar, RA no-credentials panel, clicked-card load after Edit System, in-app path guard, INI encoding, WPF-matching title; embedded tray/about/link icons, wait overlay for long operations, selected-system info panel, owned message dialogs, background-thread UI sounds (a wedged audio stop can no longer freeze the UI).
- **Linux support**: framework-dependent single-file Avalonia bundles for `linux-x64` / `linux-arm64` (the **.NET 10 runtime** is required) plus the Linux `Updater` in the same GitHub release; native launch pipeline (temp extraction, managed CHDSharp conversion, DOSBox `imgmount`, bundled `7zz`), XDG data folder, managed MP3/WAV audio, SDL2 gamepad navigation, platform-aware pickers/validation. Storefront scanning is native on Linux (Steam, Heroic, Lutris and `.desktop` games); Windows-only features (Dokan mounting, RA config injection, screenshot/hotkey, Windows-only Tools menu entries) are hidden/no-ops. Verified on Ubuntu 24.04 x64 and Fedora 44 KDE; Windows 11 ARM64 (WPF + Avalonia) and Ubuntu 24.04 ARM64 (portable + AppImage) are validated on real ARM64 hosts; please report issues.
- **Bundled tools**: XISOStudio/CHDStudio/RVZStudio replace the old batch converters; CHDStudio 3.9.4, RomValidator 2.9.2, SimpleZipDrive 3.1.1, FindRomCover 3.3.0 (now also Linux), RetroAchievementsSharp 1.0.0 per-RID CLI; per-RID tool folders; obsolete flat tool payloads are pruned on startup.
- **Release packaging**: both scripts copy `LICENSE.txt` / `README.md` / `WhatsNew.md` into every payload; the Linux bundles ship framework-dependent single-file binaries.
- **Accessibility**: every interactive control exposes an accessible name/automation id (Narrator/NVDA on Windows, Orca/AT-SPI on Linux); guardrail tests fail on missing names.
- **Tooling**: vendored PBPSharp replaced by NuGet 1.1.1 (final: 1.1.4); Avalonia 12.1.4, Roslynator 5.0.1, Meziantou.Analyzer 3.0.303, NetAnalyzers 10.0.402, Microsoft.Extensions.* / Microsoft.Data.Sqlite 10.0.13, MessagePack 3.1.12, Http.Resilience 10.10.0, NAudio 3.1.0, Microsoft.NET.Test.Sdk 18.11.0.

## 5.7.0 — 2026-09-07

- **Hash-based RA compatibility filter**: matches games by real ROM hash (archive-aware, background scanning with progress toasts) via the bundled RetroAchievementsSharp CLI.
- **Update flow**: multi-source fallback chain (primary GitHub repo → transferred org → `assets.purelogiccode.com`), updater process-handle fixes, 5-minute download timeout, toast notifications.
- **Launch fixes**: actionable dialogs for missing emulator executables and invalid executables (Win32 193), Ymir force-extraction, elevation guidance (both apps), parameter API validation.
- **Favorites & play history**: rename/remove sync, subfolder resolution, protection against wiping favorites when `system.xml` fails.
- **Other**: Easy Mode temp-folder fix, unified log-path resolution, storefront icon extraction fix, Windows/Microsoft folders creation, Raine config null-path fix, Edit System stability, standalone Debug window.
- **Tooling**: NAudio 3, Markdown.Avalonia 12, Meziantou.Analyzer 3.0.224.

## 5.6.1 — 2026-08-11

- **Update check fallback**: when the GitHub API is unreachable, the check falls back to the secondary server (`assets.purelogiccode.com` `version.txt`) and resolves both the release and updater packages; the Updater also retries the download from the secondary server when the primary source fails.
- **List-view right-click "Launch Game" fix**: the context menu now uses the selected emulator (falling back to the system's first emulator) instead of always failing.
- **Bug-report noise reduction**: expected conditions (GitHub 403/429, image-download timeouts after retry, missing files on launch/delete, updater "process not found", a GitHub release without packages for the current platform (LB-23), context-menu validation, unsupported `--language` codes) are logged at Information level and no longer sent to the bug report service.
- **`--language` startup argument**: launch with a specific language; unsupported codes fall back to English silently.
- **Localization fixes**: `strings.es.xaml` and `strings.tr.xaml` embedded as pack resources (bugs 64899-64904).
- **Updater UI**: log text and progress bar now white.
- **Misc**: `%ROMSYSTEMFOLDER%` documented in `parameters.md`, `Projec(t)64.exe` added to the emulator error-check skip list, RetroAchievements matcher addition, stale test filter removed (all tests run by default).

## 5.6.0 — 2026-08-06

- **Parameter Resolver API**: "Suggest" buttons in Edit System (AI-powered parameter suggestions with confirmation dialog), `Explanation:` prefix handling, loading overlay, URL normalization with fixed 60 s timeout.
- **Game File Watcher**: `GameFileWatcherService` auto-refreshes the game list on external ROM changes (500 ms debounce, start/stop per system).
- **7za fallback extraction** when SharpCompress fails; bundled 7za binaries across conversion tools.
- **Batch file path validation** before execution; `UseShellExecute` instead of `cmd.exe /c`.
- **OneDrive error guidance**, invalid folder-character validation, CHD support for Kega Fusion + exit-code reporting + Dokan check, **CHD mounting on ARM64** (architecture-specific CHDMounter).
- **PCSX2** permission-error detection + portable config path resolution.
- **History database migration**: `history.xml` → `history.dat` (MessagePack) with fallback.
- **Global search**: results count, AND/OR operators, better loading state.
- **Downloads**: automatic retry with exponential backoff; read-only file handling.
- **Startup robustness**: fallback logger, improved init order, timeouts for silent update check & stats, temp-folder check first.
- **F8 hotkey conflict warning**; **AI parameter suggestions** polish; **UI/UX** (cancel buttons, tooltips, loading overlays, confirmation dialogs); **encrypted RA credentials** (Windows Credential Manager/DPAPI); nested emulator settings structure.
- **Debug Window** restored (constructor + theme), `-debug` flag, `parameters.md` path fix; quote trimming.
- **GameCoverScraper removed** (use Find Rom Cover / Retro Game Cover Downloader).
- **Serilog structured logging** everywhere (`ILogger`, sinks for Debug Window, rolling file 7 days, bug reports).
- Massive **DI** + **MVVM** refactoring; nullable reference types; Meziantou analyzer; Moq added.
- Dependency updates: SharpCompress 0.50.4, Tomlyn 2.6.0, MessagePack 3.1.8, Sqlite/Extensions 10.0.10, Serilog 4.4.0, Meziantou 3.0.139, Moq 4.20.72, and more.

## 5.5.0 — 2026-05-25

Commander Genius support with an intelligent launch strategy (extract to `Documents\Commander Genius\games\`, detect nested game folder, `dir=` parameter, cleanup after exit).

## 5.4.0 — 2026-05-10

`%ROMSYSTEMFOLDER%` placeholder (system folder containing the selected ROM).

## 5.3.x — 2026-04

- **5.3.3**: improved `.bat` file support.
- **5.3.2**: auto-updater refactored into clean service architecture (`UpdateService`, `GitHubService`, `DownloadService`, …).
- **5.3.1**: fixed HTTP request timeouts (15 s) for bug reports, stats, support requests.
- **5.3.0**: **Nintendo Wii** support (official RA support).

## 5.2.0 — 2026-03-28

Virtual-drive system built around Dokan with a custom wrapper tool (SimpleXisoDrive/SimpleZipDrive).

## 5.1.0 — 2026-02-14

Store Xbox/Xbox 360 ISOs in **CHD** format and convert back to ISO on the fly at launch.

## 5.0.0 — 2026-02-11

Replaced the monolithic launcher conditionals with the **strategy-based launch pattern** (`ILaunchStrategy`) for extensibility.

## 4.9.x — 2026-01

- **4.9.1**: Microsoft NuGet package updates.
- **4.9.0**: Emulator auto-configuration on setup (RetroArch etc.).
- **4.8.0**: `ScanSteamGames` (Steam library integration).

## 4.7.0 — 2025-12-07

**Group Files by Folder** for multi-file MAME games (Software List CHDs/ROMs).

## 4.6.0 — 2025-10-30

Introduced `GameCoverScraper` (later removed in 5.6.0).

## 4.5.0 — 2025-10-11

(Error handling / parameter validation / UX improvements.)

## 4.4.x — 2025-09

- **4.4.2 / 4.4.1**: error handling, parameter validation, UX improvements.
- **4.4**: **Windows-arm64** support introduced.

## 4.3 — 2025-07-26

**Multiple System Folders**: each system can scan across multiple ROM folders.

## 4.2.0 / 4.1.0 — 2025-06/07

(Stability and incremental improvements.)

## 4.0.x — 2025-05

- **4.0.1**: parameter handling overhaul — paths in parameters converted to absolute (`ParameterValidator`, `GameLauncher`).
- **4.0**: new visual **System Selection Screen**.

## 3.13 — 2025-04-27

Batch Convert To Compressed File skips already-compressed files.

## 3.12 — 2025-03-31

Per-emulator option to turn off error notifications.

## 3.11.x — 2025-03

- **3.11.1**: file/folder path checks in the parameter field.
- **3.11**: **Play History Window** (games played + duration).

## 3.10.x — 2025-02/03

- **3.10.2**: fixed List View preview images.
- **3.10**: gamepad dead-zone exposed to the user.

## 3.9.x — 2025-02

- **3.9.1**: much faster search engine (main window + global search).
- **3.9**: enhanced Xbox + **PlayStation controller** support.

## 3.8.x — 2025-01

- **3.8.1**: bug fixes.
- **3.8**: **17-language translations** introduced.

## 3.7.x — 2024-12

- **3.7.1**: bug fixes/exception handling.
- **3.7**: BAT file generator for Xbox 360 XBLA games.

## 3.6.x — 2024-11

- **3.6.3**: temp folder moved to the Windows temp folder.
- **3.6.1**: relative `UserImagePath` preview fix.
- **3.6.0**: major `EditSystem` validation refactor.

## 3.5 — 2024-11-09

BAT file generator for Sega Model 3.

## 3.4.x — 2024-11-03

- **3.4.1**: automatic `SystemImageFolder` default (`.\images\SystemName`).
- **3.4**: new **Tools** menu.

## 3.3.x — 2024-10

- **3.3.2**: Edit System input trimming/validation.
- **3.3.1**: MAME warning-only output handling fix.
- **3.3.0**: **Image Packs** for several systems.

## 3.2 — 2024-10-22

Image-pack downloads enabled.

## 3.1 — 2024-07-18

File check before launching a favorite game.

## 3.0 — 2024-07-17

**Themes** introduced.

## 2.x — 2023-2024

- **2.15.1**: favorite star icons · **2.15**: EasyMode emulator updates · **2.14.4**: Global Search `AND`/`OR` · **2.14.3-1**: update-mechanism fixes · **2.14.0**: **Easy Mode** · **2.13.0**: experimental parameter checker · **2.12.1**: error notifications · **2.12.0**: system/image/emulator path checks · **2.11.x**: search engine, cover handling · **2.10.0.10**: vertical scroll fix · **2.9.0.90**: show-all-games option · **2.8.0.5**: **Edit System** menu · **2.7.0.1**: gamepad auto-toggle · **2.6.2.3**: `.bat` files as games · **2.4**: `mame.xml` database · **2.3**: thumbnail/gamepad menu items · **2.2**: **.NET 8.0** upgrade · **2.1**: system.xml fixes · **2.0**: major UI overhaul.

## 1.x — 2023

- **1.3**: Xbox controller support · **1.2**: fixes + CHD support · **1.1** (2023-08-29): initial release.

## Related docs

- [15 — Development](15-development.md) (version bumping)
- [16 — Updater](16-updater.md)
- `SharedAssets\WhatsNew.md` (canonical changelog)
