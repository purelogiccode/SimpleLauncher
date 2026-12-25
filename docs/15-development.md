# 15 — Development

> Build, test, publish, versioning, localization, code style.
> Related: [02 — Projects & Solution](02-projects-and-solution.md) · [14 — Testing](14-testing.md)

## Prerequisites

- .NET SDK **11.0.x** (`global.json` pins `11.0.100`, roll-forward latestMajor, no prereleases).
- Windows (the projects target `net11.0-windows` and use WPF/DPAPI).

## Build & test

```bash
# build the Avalonia-first main solution (Windows, both TFMs)
dotnet build SimpleLauncher.sln -c Debug
dotnet build SimpleLauncher.sln -c Release

# (archived WPF reference: tag wpf-reference-archive; not in the source tree, CI or routine verification)

# build one project
dotnet build SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj -c Debug

# main fast suite - Avalonia (net11.0, headless)
dotnet test SimpleLauncher.Avalonia.Tests/SimpleLauncher.Avalonia.Tests.csproj -c Debug

# WSL2 / Linux - Avalonia only (net11.0 TFM, no Windows desktop pack)
dotnet build SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj -c Debug -f net11.0
dotnet test SimpleLauncher.Avalonia.Tests/SimpleLauncher.Avalonia.Tests.csproj -c Debug
wsl dotnet test SimpleLauncher.Avalonia.Tests/SimpleLauncher.Avalonia.Tests.csproj -c Debug
```

See [14 — Testing](14-testing.md) for the fast/slow suite split. Tests are
**not** run by CI (the suites include live endpoints and real app launches); verification stays
local + WSL2. The GitHub Actions workflows only package releases and deploy the docs — see
[Continuous integration](#continuous-integration).

## Publish (win-x64 / win-arm64)

```bash
dotnet publish SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj -c Release -f net11.0-windows -r win-x64
dotnet publish SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj -c Release -f net11.0-windows -r win-arm64
```

The Windows release publishes only the Avalonia app and renames the output to `SimpleLauncher.exe`
(`scripts/package-release.ps1` does this automatically). The frozen WPF reference is archived at
tag `wpf-reference-archive`; it is not in the source tree, built by CI, published or bundled.
Shared runtime assets (`tools/`, `samples/`, `audio/`, data files and Easy Mode catalogs) live in
`SharedAssets/`.

- `RuntimeIdentifiers` are `win-x64;win-arm64`; the runtime helpers ship one payload per OS/architecture (`tools\<tool>\<rid>\`) and are resolved at runtime (see [11 - Bundled Tools](11-bundled-tools.md)).
- Release zip naming for updates: `release_{version}_{rid}.zip` (the Avalonia payload as `SimpleLauncher.exe`) + `updater_{rid}.zip` (the single `Updater.exe`, also compatible with legacy WPF installs) (see [16 - Updater](16-updater.md)).
- A `publish-check\` folder with per-RID outputs is used locally to validate published payloads.

### Release packaging script

`scripts/package-release.ps1` reproduces the Windows release artifacts (also used by CI):

```powershell
pwsh scripts/package-release.ps1 -Version 5.9.1
# -> artifacts\release\release_5.9.1_win-x64.zip, release_5.9.1_win-arm64.zip
# -> artifacts\release\updater_win-x64.zip, updater_win-arm64.zip

pwsh scripts/package-release.ps1 -Version 5.9.1 -BuildInstaller
# -> the same files plus
#    artifacts\release\SimpleLauncher-5.9.1-win-x64-setup.exe
#    artifacts\release\SimpleLauncher-5.9.1-win-arm64-setup.exe
```

- Publishes only `SimpleLauncher.Avalonia` for Windows and renames the published executable to `SimpleLauncher.exe`; the archived WPF reference is **not** published or bundled.
- Copies `LICENSE.txt`, `README.md` and `WhatsNew.md` to the payload root (`Copy-BundleDocuments`).
- The app is published **framework-dependent** (the **.NET 11 runtime** is required on the target machine), so the payload carries no runtime: it is a single executable with its managed assemblies bundled (`PublishSingleFile=true`, `SelfContained=false`), and the small set of native libraries it needs (Skia/HarfBuzz/GLES/SQLite) stays next to the exe. The updater is published the same way but additionally bundles its Avalonia natives for self-extraction, so `updater_{rid}.zip` is one self-sufficient `Updater.exe` that also works on legacy WPF-only installs.
- Validates the version against `SimpleLauncher.Avalonia.csproj` (canonical), `SimpleLauncher.Core.csproj`, the Avalonia `app.manifest` and `SimpleLauncher.Avalonia.Updater.csproj` before publishing. The archived WPF reference is excluded from validation.
- The Avalonia appsettings is the only shipped copy.
- Prunes the other architecture's helper payloads (plus the Linux-only extension-less `7zz` binary) and packages `Updater.exe` with `LICENSE.txt`, `README.md` and `WhatsNew.md` into `updater_{rid}.zip` (the updater's staging tree is cleaned before each publish so stale sidecars cannot accumulate). The per-RID helpers (`CHDMounter`, `RetroAchievementsSharp`, `SimpleXisoDrive` and `SimpleZipDrive`) keep only the target `win-{x64,arm64}` subfolder.
- Prunes debug symbol files (`*.pdb`) — never needed at runtime; the native SkiaSharp/HarfBuzzSharp symbols alone account for roughly 105 MB.

### Windows installer (`installer/SimpleLauncher.iss`)

`-BuildInstaller` compiles a per-user **Inno Setup** installer from the same payload. It
requires Inno Setup 6.5+ (`ISCC.exe` on `PATH`, in the default install folder, or passed with
`-IsccPath`); CI installs it with Chocolatey before packaging.

- **Per-user install**, default `%LocalAppData%\SimpleLauncher`, no elevation for the app files.
  The user can pick another writable folder on the Select Destination page.
- **.NET 11 bootstrap**: Setup looks for a `Microsoft.NETCore.App\11.*` folder under
  `DOTNET_ROOT`, `%ProgramFiles%\dotnet` (native and the matching `x64`/`arm64` subfolder) or
  `%LocalAppData%\Microsoft\dotnet`. If it is missing, it offers to download
  `dotnet-runtime-11.0-win-{x64,arm64}.exe` from Microsoft (or use an offline copy named
  `dotnet-runtime-11.0*-win-{x64,arm64}.exe` placed next to Setup), then elevates only
  that runtime installer. `No` opens the Microsoft download
  page and keeps Setup on the Ready page so the user can retry.
- **Uninstall keeps user data**: Inno removes only the files it installed. `settings.dat`,
  `system.xml`, logs and game media remain in the install folder; the quickstart/FAQ document how
  to delete them.
- Setup and uninstall share the app's single-instance mutex, so a running app is closed before
  files are replaced (the built-in updater still handles normal in-app updates).
- The installer is unsigned like the rest of the release; `SHA256SUMS.txt` is attached to the
  GitHub release and `docs/faq.md` explains the SmartScreen prompt.

Local smoke test (installs to a scratch folder, keeps a fake data file, then uninstalls):

```powershell
$setup = 'artifacts\release\SimpleLauncher-5.9.1-win-x64-setup.exe'
$target = 'D:\Temp\sl-install-test'
Start-Process $setup -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/NOICONS',"/DIR=$target" -Wait
New-Item -ItemType File -Path (Join-Path $target 'settings.dat') -Force | Out-Null
Start-Process (Join-Path $target 'unins000.exe') -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Wait
Test-Path (Join-Path $target 'settings.dat')   # True: user data kept
```

### Linux release packaging script

`scripts/package-release-linux.ps1` produces the portable Linux pairs (the asset names the
in-app updater looks up in the GitHub release):

```powershell
pwsh scripts/package-release-linux.ps1 -Version 5.9.1 -BuildSelfContainedPayload
# -> artifacts\release\release_5.9.1_linux-x64.zip, release_5.9.1_linux-arm64.zip
# -> artifacts\release\release_5.9.1_linux-x64.tar.gz, release_5.9.1_linux-arm64.tar.gz
# -> artifacts\release\updater_linux-x64.zip, updater_linux-arm64.zip
# -> <WorkDir>\linux-x64\selfcontained, <WorkDir>\linux-arm64\selfcontained
```

> **Planned for the next release cycle:** native `.deb` and `.rpm` packages are not part of
> this script or the release workflow yet. The target matrix, runtime/install-layout decisions
> and acceptance checklist are in
> [21 - Release Artifacts](21-release-artifacts.md). Do not add them to `release.yml`,
> `package-dry-run.yml` or `publish-fallback-r2.ps1` before that checklist is complete.

- The portable payload is published **framework-dependent single-file** for `net11.0` (the
  **.NET 11 runtime** is required; managed assemblies are bundled into the
  `SimpleLauncher.Avalonia` binary with only the native libraries beside it, mirroring the
  Windows exes); the standalone `Updater` is framework-dependent single-file as well.
- `release_{version}_{rid}.tar.gz` is the same payload in a tar archive whose entry modes are
  written explicitly (0755 for the executables, 0644 otherwise), so `tar -xzf` restores the
  executable bits even when the archive was built on Windows.
- `-BuildSelfContainedPayload` also publishes a **self-contained** payload (the .NET 11
  runtime travels with the app) for the AppImage/Flatpak packager, removes the
  framework-dependent `Updater` from it, prunes Windows-only files and applies Unix modes when
  the script runs on Linux.
- Copies `LICENSE.txt`, `README.md` and `WhatsNew.md` to every payload root
  (`Copy-BundleDocuments`, the same helper the Windows script uses).
- Windows-only helper files are pruned (`tools/**/*.exe`, `tools/**/*.dll`, the other
  architecture's `7zz`); the per-RID helpers (`CHDMounter`, `RetroAchievementsSharp`,
  `SimpleXisoDrive`, `SimpleZipDrive`) keep only the target `linux-{x64,arm64}` subfolder; the
  matching `7zz` stays as the 7-Zip extraction fallback.
- ZIP files written on Windows cannot carry Unix permission bits through `unzip`, so the
  script stamps the entries' external attributes (0755 for `SimpleLauncher.Avalonia`,
  `Updater`, `RetroAchievementsSharp` and `7zz`, 0644 otherwise) and patches the entries'
  "version made by" host system to Unix. Extracting with `unzip` restores the executable
  bits; the in-app updater preserves installed modes during a swap, applies the archive's
  mode to files an update adds for the first time, and re-applies the executable bit to a
  freshly downloaded updater.

### Native Linux bundles (AppImage + Flatpak)

`scripts/package-linux-native.sh` runs on a Linux build host (CI uses `ubuntu-latest`) and
turns the self-contained payload into the two store-style bundles:

```bash
./scripts/package-linux-native.sh \
  --version 5.9.1 --rid linux-x64 \
  --payload artifacts/publish-linux/linux-x64/selfcontained \
  --output artifacts/release
# -> SimpleLauncher-5.9.1-linux-x64.AppImage
# -> SimpleLauncher-5.9.1-linux-x64.flatpak
```

- **AppImage** — builds an AppDir (`AppRun`, `.desktop`, icon, payload under `usr/bin`), then
  runs `appimagetool`. The tool is downloaded on first use. For `linux-arm64` on an x86_64
  host it uses `ARCH=aarch64` plus the aarch64 type-2 runtime (`--runtime-file`), so the
  precompiled ARM64 payload can be packaged without ARM64 hardware.
- **Flatpak** — `flatpak build-init` / `build-finish` / `build-export` / `build-bundle` on
  `org.freedesktop.Platform//25.08`. The app runs the emulators on the host via
  `flatpak-spawn --host`, has host filesystem access for ROMs/emulators/BIOS/config files,
  and exposes `org.a11y.Bus` for screen readers. FUSE mounting is disabled inside the sandbox
  (the app uses its extraction/conversion fallbacks) because a sandbox mount is not visible to
  host emulators.
- **Cross-architecture**: both arm64 artifacts are exported from the x86_64 host because the
  payload is already compiled and no target code is executed; CI installs the x86_64 and
  aarch64 Flatpak runtimes.
- Verified on Linux Mint 22.3 x64 (X11): AppImage launched and rendered, Flatpak installed and
  launched, the Flatpak launched the host dummy emulator through `flatpak-spawn`, and the
  portable tarball extracted with correct executable bits and ran with the .NET 11 runtime.
  The arm64 AppImage and Flatpak were built and structurally verified (aarch64 ELF runtime and
  payload, aarch64 OSTree commit). The AppImage was also built and launched natively on the
  Azure `linuxarm-test` ARM64 host (2026-11-19); the Flatpak was not run there because the
  guest lacks `flatpak-builder` and the 25.08 SDK.

### macOS release packaging script

`scripts/package-release-macos.ps1` runs on macOS (CI uses the arm64 `macos-15` runner) and
produces the Apple Silicon DMG:

```powershell
pwsh scripts/package-release-macos.ps1 -Version 5.9.1
# -> artifacts/release/SimpleLauncher-5.9.1-osx-arm64.dmg
```

- Publishes `net11.0 -r osx-arm64 --self-contained true` (the .NET 11 runtime travels inside
  the `.app`) and lays it out as `Simple Launcher.app/Contents/MacOS`.
- Prunes the bundled `tools/` tree and the `Updater`: there are no macOS payloads for the
  runtime helpers, and macOS updates install the next DMG instead of using the in-app updater.
- Generates `Info.plist` (`LSMinimumSystemVersion` 15.0, bundle id
  `com.purelogiccode.simplelauncher`) and a `.icns` from `SimpleLauncher.Avalonia/icon/icon.png`.
- Ad-hoc signs the bundle with `codesign -s -` (skip with `-NoAdHocSign`); **it is not
  Developer ID signed and not notarized**, so no Apple Developer certificate is involved.
- Creates a compressed `UDZO` DMG with an Applications shortcut and verifies its contents
  with `hdiutil`.

### Cloudflare R2 fallback publishing

The secondary download fallback
(`https://assets.purelogiccode.com/Simple%20Launcher/Simple%20Launcher/`, read by the updater when
GitHub is unreachable or rate-limited) is backed by the Cloudflare R2 bucket
`simplelauncher-thumbnails` under the prefix `Simple Launcher/Simple Launcher/`.

After the packaging scripts have produced every asset (four Windows/Linux RIDs plus the
Apple Silicon DMG), publish the fallback copy:

```powershell
pwsh scripts/publish-fallback-r2.ps1 -Version 5.9.1
```

- Reads `R2_*` credentials from the environment or the gitignored `AGENTS.local.md` block
  (see the local-only notes); never commit them.
- Uploads the four `release_{version}_{rid}.zip`, the two portable Linux tar.gz files, the four
  `updater_{rid}.zip` assets, the two AppImages, the two Flatpak bundles and the macOS
  `SimpleLauncher-{version}-osx-arm64.dmg`, verifies their public URLs, then updates
  `version.txt` **last**, so clients never see a version before its assets exist. AppImages
  self-update from this copy, so they must be published with the rest. The publisher also
  refreshes `easymode_macos_arm64.xml` from the source catalog.
- `-DryRun` prints the plan; `-ReleaseDir` selects a non-default package folder.
- The manual `release.yml` workflow runs this publisher automatically after creating/updating the
  GitHub release, using the `R2_*` repository secrets. Local/manual releases still run the script
  explicitly.

### Publish the Avalonia app (multi-targeted)

The Avalonia app targets both `net11.0` (Linux) and `net11.0-windows` (Windows), so the
target framework **must** be specified when publishing:

```bash
dotnet publish SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj -c Release -f net11.0-windows -r win-x64
dotnet publish SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj -c Release -f net11.0-windows -r win-arm64
dotnet publish SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj -c Release -f net11.0 -r linux-x64
dotnet publish SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj -c Release -f net11.0 -r linux-arm64

# Verify the output includes the runtime helpers + updater
ls SimpleLauncher.Avalonia/bin/Release/net11.0/linux-x64/publish/ | head -20
ls SimpleLauncher.Avalonia/bin/Release/net11.0-windows/win-x64/publish/Updater* 2>/dev/null | head
```

The Windows publish output names the app `SimpleLauncher.Avalonia.exe`; the release packaging
script renames it to `SimpleLauncher.exe`.

- The `net11.0` TFM is **Linux/macOS-only** (audio output uses ALSA + managed decoders). Publishing it
  with a Windows RID (`-f net11.0 -r win-x64`) is rejected by a build guard: the `WINDOWS`
  symbol would not be defined, so `PlaySoundEffects` would take the ALSA path and fail on
  Windows (`DllNotFoundException: libasound`, no Windows native binary is shipped).
- MP3 and WAV sound effects need **no native libraries** on Linux/macOS (NLayer +
  `WaveFileReader`); FLAC/Ogg/Opus use the system `libsndfile` (`sudo apt install libsndfile1`
  on Debian/Ubuntu). A missing `libsndfile`/`libasound`, a missing audio device or a corrupt
  sound file is logged at **Information** level (never reported as a bug) and playback is skipped.
- The Windows publish uses Media Foundation + WaveOut, so neither `libsndfile` nor ALSA is needed there.
- Windows-only features (F8 global hotkey, active-window screenshot) are compiled with
  `#if WINDOWS` (defined only on the `net11.0-windows` TFM) and pull `System.Drawing.Common`
  as a package reference conditional on that TFM; the tray icon is cross-platform.
- **WSL2 smoke test (Linux):** after `publish -f net11.0 -r linux-x64`, run the binary under WSLg: `wsl ./SimpleLauncher.Avalonia/bin/Release/net11.0/linux-x64/publish/SimpleLauncher.Avalonia` —   window 1280×800 should map, single-instance mutex enforces one instance, tray icon is NoOp on WSL2. The full headless fast suite also runs on WSL2 without a display: `wsl dotnet test SimpleLauncher.Avalonia.Tests/... -c Debug` (3,377 tests via `Avalonia.Headless`; the same suite also runs natively on macOS).

## Build metadata and dependencies

- `Directory.Build.props` centralizes common project settings (`Company`, `LangVersion`,
  `Nullable`, `ImplicitUsings`, `GenerateDocumentationFile`, `NeutralLanguage`, and copying XML
  documentation out of the output folder). Test projects disable documentation generation
  explicitly.
- `Directory.Packages.props` enables Central Package Management for the solution: each NuGet
  package has one `PackageVersion` entry and `.csproj` files use versionless
  `<PackageReference Include="..." />`.
- `SimpleLauncher.Avalonia\Composition\AvaloniaServiceRegistration.cs` owns the Avalonia DI
  registrations; `AppLogging` configures Serilog, `StartupOrchestrator` runs post-DI startup,
  `StartupArguments` parses language arguments, and `ShutdownCoordinator` runs ordered cleanup.
  `App.axaml.cs` keeps single-instance handling, lifetime wiring, and global exception handlers.
  Fire-and-forget startup work is tracked by Core's `BackgroundTaskTracker` and cancelled/drained
  during shutdown; `LaunchSession` owns launch timing (`TimeProvider`, with `TimeProvider.System`
  registered in DI) and cleanup resources via `AsyncResourceScope` (conversion strategies,
  DOSBox/ISO flows, and CHD/ZIP mount processes register cleanup there instead of duplicating
  `try/finally` release blocks); `LauncherService` uses the injected clock for play-time
  measurement and `PlayHistoryManager` accepts it for record timestamps/legacy fallback
  (`PlayHistoryClockTests`, guarded by `LauncherAndPlayHistoryUseInjectedClockInsteadOfDateTimeNow`).
  `GamePadController`, `SdlGamepadBackend`, `GamepadNavigationService`, and
  `SystemImageResolverService` also take an optional `TimeProvider` for reconnect throttling,
  gamepad repeat timing, and the image-file cache lifetime (`GamepadNavigationServiceTests`,
  `SystemImageResolverServiceTests`, guarded by `GamepadAndImageResolverUseInjectedClockInsteadOfAmbientTime`).
  UI-thread marshaling in ViewModels and non-view services uses Core's `IDispatcherService`
  (`Invoke`, `InvokeAsync`, `Post`, `CheckAccess`) implemented by `AvaloniaDispatcherService`
  instead of direct `Dispatcher.UIThread` calls; the loading overlay/status bar, gamepad
  navigation, and Easy Mode/Global Stats/Download Image Pack/Debug/Main ViewModels use the
  injected dispatcher, guarded by `ViewModelsAndUiServicesUseDispatcherServiceInsteadOfDirectDispatcher`
  and verified with a recording dispatcher (`AvaloniaLoadingOverlayServiceTests`). Store scanners
  avoid blocking process waits: `ScanMacApplications` awaits `plutil` with a 5-second timeout
  linked to the scan token, kills it on timeout/cancellation, and is guarded by
  `StoreScanningUsesAsyncProcessHandling`.
  Stale async work
  is rejected through Core's thread-safe `OperationGeneration` token, used by
  `ViewLoadCoordinator` for `MainViewModel` view loads, both RetroAchievements windows,
  `CoverImageLoader` cache invalidation, and the Favorites/Play History section view models
  (stale loads never overwrite newer rows or clear the newer spinner). Main-window
  bounds persistence lives in `WindowBoundsStore` and is written atomically through Core's
  `AtomicFileWriter`; Theme menu population/application lives in `ThemeMenuCoordinator`. All
  emulator configuration injectors and the RetroAchievements emulator configurator also write
  through `AtomicFileWriter` (guarded by an architecture test), so locked config files are
  replaced with the shared retry/unique-temp strategy instead of direct `File.WriteAll*` calls.
  System configuration XML read/write services share Core's `SystemXmlSerialization` and write
  atomically through `AtomicFileWriter` while preserving the portable-mode LocalAppData fallback;
  legacy favorites/play-history/settings saves likewise use `AtomicFileWriter` with the same
  fallback semantics instead of duplicated retry/temp-file loops.
  Emulator post-exit classification, dialogs, and AI-fix coordination live in `EmulatorExitAnalyzer`;
  ZIP/7Z/RAR archive validation, inspection, extraction, and mounted-tree lookup live in
  `ZipArchiveInspector` (separate from `MountZipFiles` process orchestration); the Unix
  extracted-archive fallback launcher lives in `ZipExtractedArchiveLauncher` and cleans its
  temporary extraction through `LaunchSession`. The three `MountZipFiles` launch flows share
  archive validation and Windows Dokan process orchestration/cancellation helpers, with
  `MountZipFilesDokanTests` covering the pre-flight branches.
  `SettingsManagerService` is partial: core settings properties/access and disposal stay in the
  ~300-line main file, unified-database exchange and per-system play-time persistence live in
  `SettingsManagerService.Persistence.cs`, legacy XML load/build lives in
  `SettingsManagerService.Xml.cs`, validation sets/rules live in
  `SettingsManagerService.Validation.cs`, legacy load/fallback/credential translation live in
  `SettingsManagerService.Load.cs`, snapshot copy/default reset live in
  `SettingsManagerService.State.cs`, and save orchestration lives in
  `SettingsManagerService.Save.cs`. `AvaloniaCheckForUpdatesService` is likewise split into
  core, version/asset resolution, updater launch, and AppImage replacement partial files.
  Application windows, view models, and services receive an injected `ILogger`; static Serilog
  `Log.*` usage is restricted by architecture tests to the composition/bootstrap root and a small
  allowlist of static XAML-boundary bitmap/theme helpers. `EditSystemWindow` delegates pure
  normalization/validation rules (base-folder prefixes, path/format/emulator checks, default-folder
  resolution, safe image paths) to `Services/SystemEditor/SystemEditorInput.cs`, and its loading,
  actions, pickers, parameter suggestions, save pipeline, and validation helpers live in
  `EditSystemWindow.Load.cs`, `.Actions.cs`, `.Pickers.cs`, `.Parameters.cs`, `.Save.cs`, and
  `.Validation.cs` partials.
  Game card creation, display-title cleanup, favorite/play-history hydration, and Show Games
  filtering live in `Services/GameCards/GameCardLibraryService.cs`; RetroAchievements hash-scan
  matching lives in `Services/RetroAchievements/RetroAchievementsGameFilterService.cs`, leaving
  `MainViewModel` to coordinate view state and navigation; search/debounce, RetroAchievements
  filter/rescan, navigation, and launch/favorite methods are separated into
  `MainViewModel.Search.cs`, `.RetroAchievements.cs`, `.Navigation.cs`, and `.Launching.cs`.
  Test-only overrides (unified database path, native
  SQLite probe, legacy settings path) are `AsyncLocal`, the legacy migrator uses a thread-safe
  once-per-database-path guard, so parallel test
  classes stay isolated without serialized test collections. `LauncherService` delegates command
  argument/ROM-placeholder resolution to `EmulatorArgumentBuilder` and emulator format/flag
  pre-flight checks to `EmulatorPreflightValidator`; its launch pipeline, regular-emulator launch,
  direct launch types, and shared helpers are separated into partial files. System-selection
  orchestration uses the awaited `HandleSystemSelectionChangedAsync` path (no blocking sync
  wrapper; guarded by `SystemSelectionOrchestratorUsesAsyncSelectionHandling`); cards, context menus,
  accessibility attributes, and batched background icon decoding live in
  `Services/SystemSelection/SystemSelectionGridBuilder.cs`; `MainWindow` menu-bar handlers live
  in the `MainWindow.Menu.cs` partial, quick actions/letter bar in `MainWindow.QuickActions.cs`,
  game-card interaction in `MainWindow.GameCards.cs`, page-section grid handlers in
  `MainWindow.PageSections.cs`, system-selection/config-refresh flows in
  `MainWindow.SystemSelection.cs`, window lifecycle/startup/sidebar/bounds flows in
  `MainWindow.Lifecycle.cs`, pagination/game-grid sorting and list-view interaction in
  `MainWindow.GameGrid.cs`, section/search/top-bar/nav-rail/RA window handlers in
  `MainWindow.Navigation.cs`, menu-bar preference handlers in `MainWindow.Menu.cs` and
  tool/action handlers in `MainWindow.ToolsMenu.cs`, toast presentation in `MainWindow.Toast.cs`, and game
  context-menu context building/extra actions (details, clipboard, reveal-in-folder, edit-system)
  live in `Services/ContextMenus/GameContextMenuCoordinator.cs`, so the main window file keeps
  lifecycle/shell wiring. Library view loads own a
  cancellation source: a newer navigation cancels the superseded scan, with the token flowing
  through card building into cached folder enumeration (partial scans are never cached).
  `Services/ViewLoad/ViewLoadCoordinator.cs` owns view-load generation, cancellation, and the
  loading-overlay reference (including random-pick and RA-filter superseding paths, with tests in
  `ViewLoadCoordinatorTests`), so superseded loads return null without stranding the overlay.
  `IAppDataStore` (`Core/Services/UnifiedSettings`) is the unified-database storage boundary;
  `UnifiedSettingsDatabaseStore` is the SQLite implementation used by DI; settings, favorites,
  play-history, system manager, system configuration writer, Edit System backup, and legacy
  migrator accept an injected store for hermetic tests; `UnifiedSettingsDatabaseStore` is the
  only direct SQLite caller (architecture-guarded). `LegacyMigrationTests` covers migration,
  merge, corrupt-database quarantine/import, pre-merge database backups, and failed-write
  cleanup/retry behavior; `UnifiedSettingsDatabaseTests` covers corrupt-file quarantine and
  independent database backups.
  `IUserDialogService`/`UserDialogRequest`/`UserDialogText` (`Core/Interfaces`, `Core/Models`) is
  the keyed dialog contract: callers pass localization keys, button/icon choices, optional extra
  paragraphs and format arguments, or compose dynamic messages from localized and literal text
  (`UserDialogText.Localized`, `.Literal`, `.Concat`) and raw runtime text via `UserDialogRequest`
  factories, and the Avalonia adapter resolves them from the JSON packs through
  `MessageBoxLibraryService`. Context-menu media/browser errors, extraction/disk-space notices,
  ISO execution-policy warnings, emulator configuration injection results, editor validation
  prompts, search/stats errors, the pure parameterless notifications, parameterized/dynamic
  notices and confirmations now use keyed/composed requests; `UserDialogRequest` compares by value
  for callers/tests. Launch-error dialogs and their optional open-log workflow live in
  `Core/Services/Dialogs/LaunchErrorDialogCoordinator.cs`; download/extraction prompts,
  emulator/core download-link errors, and their debug-log side effects live in
  `DownloadDialogCoordinator.cs`; Azahar/PCSX2 configuration permission warnings live in
  `ConfigurationInjectionDialogCoordinator.cs`; MAME and Geolith help warnings live in
  `EmulatorErrorDialogCoordinator.cs`; manual-update and updater-launch guidance live in
  `UpdateDialogCoordinator.cs`; parameters.md/mame.dat/history/required-files reinstall or shutdown
  prompts and the corrupt system.xml recovery prompt live in `RecoveryDialogCoordinator.cs`;
  mount-failure and Dokan-driver prompts live in `MountDialogCoordinator.cs`. `HelpUserManager`
  logs missing/empty/unreadable/invalid `parameters.md` conditions at Information (with an
  injectable file path for tests; `HelpUserManagerTests`), so expected recovery states stay out
  of the bug-report sink. All sit over
  `IUserDialogService` with external URL/folder launching through `IExternalLinkService`
  (`AvaloniaExternalLinkService` wrapping `ExternalLinkHelper` and the window's `TopLevel`, with
  `SystemExternalLinkService` as a Core fallback) and reinstall/quit actions through
  `IApplicationRecoveryService` (`AvaloniaApplicationRecoveryService` delegating to the update and
  quit services), keeping the dialog adapter free of process-launch and message-catalog logic.
  `IMessageBoxLibraryService` has been retired (down from 311 helpers); all call sites depend
  on `IUserDialogService`, implemented by the ~128-line `MessageBoxLibraryService` UI adapter.
  `IUserDialogAvailability` lets recovery workflows skip follow-up shutdown when no dialog owner is
  available. `DetectMissingResourceStringsTests` scans both keyed request factories and
  `UserDialogText.Localized` keys for missing resource strings; `EmulatorErrorDialogCoordinatorTests`,
  `UpdateDialogCoordinatorTests`, `RecoveryDialogCoordinatorTests`, `MountDialogCoordinatorTests`,
  and `DialogWorkflowCoordinatorTests` cover coordinator requests, external-link/folder behavior,
  and reinstall/shutdown actions.
  `GamePadController` defers Windows XInput/DirectInput hardware initialization until
  `StartAsync`, so resolving the DI graph or constructing test doubles never probes or acquires a
  gamepad. The F8 global hotkey and active-window screenshot use `IGlobalHotkeyService` and
  `IActiveWindowScreenshotService` adapters: Windows registers `AvaloniaGlobalHotkeyService`/
  `AvaloniaActiveWindowScreenshotService`, while portable/other targets register no-op
  `Unsupported*` adapters. `ISelectedWindowScreenshotService` likewise carries the context-menu
  selected-window screenshot workflow (`AvaloniaSelectedWindowScreenshotService` on Windows,
  `UnsupportedSelectedWindowScreenshotService` no-op elsewhere), and the context menu shows the
  Take Screenshot entry only when `IsSupported` is true, keeping both context-menu files free of
  `#if WINDOWS` (`TakeScreenshotPlatformTests`).
  Steam's Windows-only JPG/ICO artwork conversions live behind `SteamArtworkConverter` (no-op on
  other targets) so `ScanSteamGames` no longer needs `#if WINDOWS`. macOS DMG bundle installation
  (`hdiutil`/`ditto`/`xattr`, mount cleanup, execute-bit restoration) lives in
  `Core/Services/DownloadService/MacDiskImageInstaller.cs`, while `DownloadManager` handles the
  download/install-path selection.
  `IPlatformCapabilities` (`Core/Interfaces`) exposes platform identity, Dokan/FUSE mount
  availability, and filesystem case-sensitivity; its default `SystemPlatformCapabilities`
  implementation (`Core/Services/PlatformServices`) owns the OS/native-driver probes. All mount
  services (`MountChdFiles`, `MountZipFiles`, `MountXisoFiles`, `MountXisoDrive`), the XISO/Xemu
  launch strategies, and `ZipArchiveInspector` consume the injected capability contract instead
  of calling `OperatingSystem.Is*`, `DokanValidation`, or `FuseValidation` directly;
  `SystemPlatformCapabilitiesTests` uses fake capabilities to exercise Unix/unsupported branches on
  Windows, and `ArchitectureGuardTests.MountServicesUsePlatformCapabilitiesInsteadOfDirectOsProbes`
  guards the boundary.
  Bounded waits use Core's cancellable `PollingHelper` (`PollResult` with timeout/abort outcomes)
  instead of hand-rolled delay loops in the mount services; the FUSE/XISO/CHD wait helpers accept
  bounded timeout/poll/cancellation seams, and `MountRaceTests` covers mount timeout diagnostics,
  missing mount paths, early process exit/abort, wait cancellation, invalid-tool process start
  failure, and cleanup of Unix mount points when the mount process already exited.
  `IExtractionService`/`ExtractionService` accept optional cancellation tokens on both extraction
  paths, check them through SharpCompress entry copies, path validation, lock-retry delays and
  7za waits, and clean up only files written by the cancelled run plus tracking markers/temp
  staging (`ExtractionServiceTests` covers pre-cancel, lock-retry cancellation, and mid-extraction
  cancellation preserving pre-existing files). The RetroAchievements hash scanner forwards its
  scan token to archive extraction. `LaunchContext.CancellationToken` flows from
  `LauncherService.HandleButtonClickAsync`/`LaunchRegularEmulatorAsync` into extraction and the
  CHD/ZIP/ISO/XISO mount service interfaces and strategies; pre-cancelled mounts throw without
  dialogs and clean up processes/mount points (`MountCancellationTests`, `MountRaceTests`), and
  cancellation skips emulator launch error reporting. Direct launcher methods accept optional tokens;
  batch waits use cancellable async waits with timeout/kill cleanup, direct executable waits are
  async, and pre-cancelled calls reject before process start (`DirectLaunchCancellationTests`).
  Storefront scans accept optional cancellation tokens in `GameScannerService.ScanForStoreGamesAsync`
  and `IGamePlatformScanner.ScanAsync`; the token reaches scanner loops, image download HTTP
  requests/retry waits, classification API calls (linked to their per-request timeouts), and the
  Microsoft Store PowerShell helper. Cancelled scans reject without saving a system entry or
  surfacing an error dialog, concurrent callers share the active scan, and the main-window scan
  and first-run flows pass the UI reset token (`GameScannerServiceTests`). `ParameterResolverService`
  and the RetroAchievements API methods accept optional cancellation tokens linked to their request
  timeouts; caller cancellation propagates instead of being classified as a timeout (`ParameterResolverServiceTests`,
  `RetroAchievementsServiceNetworkFailureTests`). Both RetroAchievements windows own an active-load
  cancellation source, cancel superseded tab loads and cancel on close; the profile ViewModel and
  both windows stop quietly on cancellation (`RetroAchievementsViewModelTests`,
  `RetroAchievementsWindowNoCredentialsTests`). File deletion retries live once in Core's
  `DeleteFiles` helper: `DeleteFilesService` delegates to it, async deletion accepts a
  `CancellationToken` plus an injectable `TimeProvider` for retry delays, and locked-file waits
  cancel promptly (`DeleteFilesServiceTests`); the sync compatibility path keeps a bounded
  `Thread.Sleep` retry.
  Remote-service credentials come from
  the immutable `IApiKeyProvider` (`ApiKeyProvider`, registered in DI) decoded from configuration;
  there is no process-wide mutable API-key state. Windows receive their dependencies (including an
  injected `IServiceProvider` where child dialogs are created) through constructors; the only
  remaining `App.ServiceProvider` fallbacks are XAML converter/markup-extension lookups.
  Application windows, services, and view models (including `LauncherService`, `MainWindow`, and
  `MainViewModel`) receive `ILogger` through DI; Core static helpers accept optional `ILogger`
  seams. `ArchitectureGuardTests.CoreSourcesDoNotUseStaticSerilogLogger` forbids direct `Log.*`
  calls in `SimpleLauncher.Core`, and
  `AvaloniaSourcesDoNotUseStaticSerilogLoggerOutsideCompositionAndStaticUiHelpers` keeps static
  `Log.*` confined to the Serilog bootstrap/composition root and the small allowlist of static
  XAML-boundary bitmap/theme helpers.
- `ArchitectureGuardTests` protects key boundaries: `SimpleLauncher.Core` cannot reference or
  import UI frameworks, `SimpleLauncher.Diagnostics` has no project references, `#if WINDOWS` is
  restricted to approved platform-adapter/composition files in both Core and the Avalonia app,
  mount services and strategies keep platform probes behind `IPlatformCapabilities`,
  `UnifiedSettingsDatabase` calls stay behind `IAppDataStore`, and `App.ServiceProvider` lookups
  stay limited to XAML boundaries. Core keeps helper/implementation types out of the public
  surface unless a contract or serialized model requires it (tests access internals through
  `InternalsVisibleTo`); `DatabaseFileState` is a top-level public contract enum and the SQLite
  implementation stays internal.

## Versioning

Version `5.9.7` must stay in sync across the shipped app and its release components:

- `SimpleLauncher.Avalonia\SimpleLauncher.Avalonia.csproj` (`AssemblyVersion`, `FileVersion`, `Version`) — **canonical**
- `SimpleLauncher.Core\SimpleLauncher.Core.csproj` (same three)
- `SimpleLauncher.Diagnostics\SimpleLauncher.Diagnostics.csproj` (same three)
- `SimpleLauncher.Avalonia\app.manifest` (`assemblyIdentity version`)
- `SimpleLauncher.Avalonia.Updater\SimpleLauncher.Avalonia.Updater.csproj` (same three)

The test projects (`SimpleLauncher.Avalonia.Tests`, `SimpleLauncher.Avalonia.SlowTests`) and
`SimpleLauncher.ResourceTranslator` carry the same version metadata for diagnostics; keep them
aligned when bumping. The archived WPF reference is intentionally excluded.

`SimpleLauncher.Avalonia.Tests\VersionConsistencyTests` enforces the Avalonia manifest, the
shared Core csproj and the updater against the canonical Avalonia version in the main fast
suite. `scripts/package-release.ps1`, the Linux/macOS packaging scripts and the winget
generator read/validate the same set.

## Localization

- **One shared pack set**: `SimpleLauncher.Core\Localization\strings.{code}.json` (ar, bn, de, en, es, fr, hi, id, it, ja, ko, nl, pt-BR, ru, tr, ur, vi, zh-Hans) - UTF-8 without BOM, 2-space indent, `StringComparer.OrdinalIgnoreCase` key order. `strings.en.json` is the canonical key set (2701 keys, all files in full key parity).
- Avalonia **embeds** the packs as manifest resources (`SimpleLauncher.Avalonia.Resources.strings.{code}.json`, loaded by `LocalizationService` via `Assembly.GetManifestResourceStream`; no loose `Resources` folder ships). The archived WPF reference embedded the same packs as pack resources.
- `SimpleLauncher.ResourceTranslator` (OpenRouter API, default `z-ai/glm-5.3-flash`) translates missing keys into the shared packs; see its [README](../SimpleLauncher.ResourceTranslator/README.md).
- Unit tests guard against common translation issues: keys used in source but missing from English (auto-added with fallbacks), duplicate keys, mismatched fallbacks, empty values, key parity and key counts.
  - WPF: `DetectMissingResourceProviderKeysTests` and `DetectMissingResourceStringsTests` scan the WPF sources (`_resourceProvider.GetString(...)`, `TryFindResource(...)`) and auto-add missing keys to `strings.en.json`; `DetectDuplicateResourceKeysTests`, `DetectAlphabeticalOrderingTests`, `ResourceFileLoadingTests` and `LocalizationResourcePackagingTests` cover the packs and the embedded payload.
  - Avalonia: `DetectMissingResourceStringsTests` scans the Avalonia source (`.cs` `GetString(...)` calls and `.axaml` `{ext:Translate Key}` usages) and auto-adds missing keys; `LocalizationTests.EveryLanguageFileSharesTheEnglishKeySet` fails with a per-language missing-key list when files are out of sync. The main suite also carries copies of `DetectDuplicateResourceKeysTests`, `DetectAlphabeticalOrderingTests`, `LocalizationTemplateTests` and `VersionConsistencyTests` so those shared guards survive the WPF solution split.
  - The WPF and Avalonia auto-add tests mutate the same `strings.en.json`; they serialize writes with a cross-process named mutex, so the suites are safe to run in parallel.
- Add a new language: create `strings.{code}.json` (UTF-8 without BOM + sorted), add the code to `LocalizationService.AvailableLanguages`/`AvaloniaLanguageMenuService`, run the translator, and update the resource-key tests if needed.

## Static analysis & code style

- **Meziantou.Analyzer 3.0.362**, **Microsoft.CodeAnalysis.NetAnalyzers 11.0.101** and **Roslynator.Analyzers 5.0.1** (all `PrivateAssets`).
- `Nullable` enabled everywhere; `LangVersion 15`; implicit usings + global `using System.IO; using System.Net.Http; using Serilog;`.
- `NoWarn` in app: `NU1903;CS0436`.
- Tests must satisfy the analyzers (e.g. `StringComparison` overloads on string assertions).
- **Every regex must specify a match timeout** (Meziantou `MA0009`): `[GeneratedRegex(pattern, options, 1000)]` (add a culture before the timeout only when needed: `[GeneratedRegex(pattern, options, 1000, "pt-BR")]`), and pass a `TimeSpan`/milliseconds to `new Regex(...)` and static `Regex.Match/IsMatch/Replace/Split/Matches` calls. `Regex.Escape`/`Unescape` need no timeout.
- Conventions observed in the codebase: services take Serilog `ILogger`; UI services use the host-interface pattern (`Initialize(host)`) instead of receiving windows; ViewModels use CommunityToolkit.Mvvm.

## Continuous integration

GitHub Actions builds the solution, packages releases and deploys documentation — it never runs
the test suites (they include live endpoints and real app launches; run them locally).

| Workflow | Trigger | What it does |
|---|---|---|
| `.github/workflows/ci.yml` | push to `master` (non-docs paths) and pull requests | Build-only: Avalonia-first `SimpleLauncher.sln` Debug **and Release** builds on `windows-latest`, plus the Avalonia `net11.0` Debug/Release and updater `net11.0` builds on `ubuntu-latest`. All builds use `-warnaserror`. The archived WPF reference is not built by CI. Never runs tests. |
| `.github/workflows/package-dry-run.yml` | push/PR touching the app projects or packaging scripts (or manual) | Packages every release asset with the same scripts as the release workflow (Windows, Linux and the macOS DMG on `macos-15`), uploads the archives as workflow artifacts and verifies the Linux payload layout/executable bits and the DMG bundle layout - without creating a GitHub release. The version is read from `SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj`. |
| `.github/workflows/release.yml` | manual (`workflow_dispatch`) with a version | Packages the Avalonia-only Windows bundle (`SimpleLauncher.exe`) for `win-x64` + `win-arm64` via `scripts/package-release.ps1`, the Linux bundles for `linux-x64` + `linux-arm64`, and the Apple Silicon `osx-arm64` DMG via `scripts/package-release-macos.ps1`; uploads the artifacts and creates/updates the `release{version}` GitHub release with every Windows/Linux/macOS asset. Options: skip release creation, provide custom release notes. |
| `.github/workflows/docs.yml` | push to `master` touching `docs/**` (or manual) | Deploys GitHub Pages from `docs/` and syncs the wiki via `scripts/sync-wiki.py`. |

`master` requires the two build checks from `ci.yml` for pull-request merges (direct pushes are
still allowed). The required contexts are the job names **Build solution (Windows)** and
**Build Avalonia net11.0 (Linux)** — keep them stable when editing the workflow.

To publish a release: bump the version everywhere (see [Versioning](#versioning)), commit and
push, then run **Actions → Publish release → Run workflow** with the new version.

## Publishing the docs (Pages + wiki)

The `docs\` folder is published in two places:

### GitHub Pages (via Actions)

The site is served from `docs/` as a **static landing page** plus the **docsify** documentation (client-side rendering, no build step):

1. Enable once in repo settings: **Settings → Pages → Build and deployment → Source: GitHub Actions**.
2. The `docs.yml` workflow deploys `docs/` on every push to `master` that touches docs (or manually).
3. URLs: landing page `https://purelogiccode.github.io/SimpleLauncher/`, docs `https://purelogiccode.github.io/SimpleLauncher/docs.html`.

`docs/index.html` (landing page), `docs/landing.css` / `docs/landing.js` (landing assets), `docs/analytics.js` + `docs/analytics-config.js` (opt-in cookie-free analytics), `docs/media/` (screenshots, 20-second tour, OG image), `docs/docs.html` (docsify loader), `docs/site.css` (the docs dark/light theme), `docs/_sidebar.md` (TOC) and `docs/.nojekyll` are the site assets. The landing page redirects old `#/...` documentation links to `docs.html#/...`. To enable analytics, set the GoatCounter code or Plausible domain in `docs/analytics-config.js` and redeploy; while `provider` is `none`, no analytics requests are made. `docs/_sidebar.md` is the **single source for both side menus**: docsify reads it directly, and the wiki sync preserves its headings, group labels and order when it writes `_Sidebar.md`. `docs/parameters.md` is a **copy** kept for the site and wiki, and `docs/manual-tests.md` is the canonical manual checklist (the old repo-root `ManualTests.md` was removed):

- `docs/parameters.md` ← `SharedAssets/parameters.md` — refresh it whenever the canonical file changes.
- `docs/manual-tests.md` — edit it directly; it is the only manual checklist.

### GitHub Wiki (CI + local script)

The wiki is a separate git repo (`SimpleLauncher.wiki.git`); the default `GITHUB_TOKEN` cannot push to it, so the `docs.yml` workflow syncs it with a `WIKI_PAT` secret (classic PAT, `repo` scope). Without that secret the wiki job warns and skips.

```bash
python scripts/sync-wiki.py --dry-run   # preview
python scripts/sync-wiki.py             # clone/pull, rewrite, commit, push
```

The script maps `docs/README.md` → `Home`, copies all `docs/NN-*.md` as pages, and **protects the `parameters` page** (`https://github.com/purelogiccode/SimpleLauncher/wiki/parameters`) — the app opens this URL (`EditSystemWindow.xaml.cs`, config key `WikiParametersUrl`), so it is never deleted and is refreshed from `docs/parameters.md`. Stale pages are deleted, `_Sidebar.md` is regenerated, and markdown links are rewritten to the flat wiki namespace.

## Release workflow (from git history & What's New)

1. Implement features/fixes; keep `WhatsNew.md` updated with a release section.
2. Bump version in the places listed under [Versioning](#versioning).
3. Run the fast suites during iteration; run **both slow suites before deploying** (see [14 — Testing](14-testing.md)).
4. Run **Actions → Publish release** with the new version — it packages the Windows and Linux RIDs (`release_{version}_{rid}.zip` + `updater_{rid}.zip` for `win-x64`, `win-arm64`, `linux-x64`, `linux-arm64`) and creates the GitHub release. Locally, `pwsh scripts/package-release.ps1 -Version <version>` and `pwsh scripts/package-release-linux.ps1 -Version <version>` produce the same packages. The workflow can also be run with **Create or update the GitHub release** unchecked to only build the zips as workflow artifacts. The optional **release notes** input is written into the release body (for example the current `WhatsNew.md` section).
5. The in-app updater and silent update check use the GitHub `releases/latest` API, with an automatic fallback to the secondary server (`assets.purelogiccode.com/…/version.txt` + the hosted packages) when GitHub is unreachable or rate-limited (HTTP 403/429). Keep `version.txt` and the hosted packages on that server **in sync with each release** — they are maintained outside this repository.

## Related docs

- [02 — Projects & Solution](02-projects-and-solution.md)
- [14 — Testing](14-testing.md)
- [16 — Updater](16-updater.md)
- [17 — Release Notes](17-release-notes.md)
