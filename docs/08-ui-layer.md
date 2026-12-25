# 08 - UI Layer

> Windows, pages, ViewModels, UI services, menus, themes, languages, screenshots.
> Related: [04 - Architecture](04-architecture.md) — [07 - Core Services](07-core-services.md)

The UI layer is the Avalonia application `SimpleLauncher.Avalonia` (Windows, Linux and macOS).
The frozen WPF reference is archived at tag `wpf-reference-archive` and is not part of the active
tree or build.

## MainWindow — the central host

`MainWindow` is split into focused partial files so the main file keeps layout, wiring and window
lifecycle. It implements the host interfaces consumed by UI services: `ISystemSelectionHost`,
`IAvaloniaLoadingOverlayHost`, `IAvaloniaStatusBarHost`, `IUiResetHost`, `IPaginationHost` and
`ILaunchFeedback` (for launch feedback toasts). Child dialogs are created through the injected
`IServiceProvider`; the window itself does not use the static `App.ServiceProvider`.

| Partial file | Responsibility |
|---|---|
| `MainWindow.axaml.cs` | Layout wiring, constructor, core window members |
| `MainWindow.Lifecycle.cs` | Startup, watcher refresh, sidebar counts, window bounds, close/cleanup |
| `MainWindow.SystemSelection.cs` | System-selection grid, edit/delete from grid, selection screen refresh |
| `MainWindow.GameGrid.cs` | Pagination, game-grid sorting, list-view interaction |
| `MainWindow.Navigation.cs` | Section switching, search, top bar/nav rail, RetroAchievements window handlers |
| `MainWindow.QuickActions.cs` | Quick actions and the letter filter bar |
| `MainWindow.GameCards.cs` | Game-card interaction and context-menu hooks |
| `MainWindow.PageSections.cs` | Favorites / Play History / Global Search page-section grid handlers |
| `MainWindow.Menu.cs` | Settings/appearance checkmarks and preference menu clicks |
| `MainWindow.ToolsMenu.cs` | Cover downloads, stats/about/support, toggles, Easy/Expert mode, import/scan, RetroAchievements, emulator config, donate/AppData/exit |
| `MainWindow.Toast.cs` | Toast presentation |
| `MainWindow.UIResetHost.cs` | UI reset state and cancellation token |
| `MainWindow.LoadingOverlayHost.cs` | Loading-overlay host accessors |
| `MainWindow.SystemSelectionHost.cs` | System-selection host accessors |

`MainWindow.Window_Opened` loads the system list without scanning ROM counts, runs the first-run
wizard/store scan when no systems exist, and shows the system-selection grid. ROM counts, file
watchers and library scans start after a system (or All Games) is opened.

## Windows (26 root windows + 21 inject dialogs)

| Window | Purpose |
|---|---|
| `AboutWindow` | Version, "Check for Updates", update history, links |
| `DebugWindow` | Live Serilog log viewer (singleton; `-debug` flag; hide-on-close) |
| `DosBoxFileSelectionWindow` | DOSBox multi-file picker (`.conf/.bat/.exe/.com`) |
| `DownloadImagePackWindow` | Download & extract image packs |
| `EasyModeWindow` | Guided system setup wizard (downloads, add system); hosts `EasyModeView` |
| `FirstRunWizardWindow` | First-run Welcome → Add System (embedded `EasyModeView`) → Finish |
| `EditSystemWindow` | Expert Mode system editor with validation; split into `.Load`, `.Actions`, `.Pickers`, `.Parameters`, `.Save`, `.Validation` partials and delegates pure rules to `Services/SystemEditor/SystemEditorInput.cs` |
| `GameDetailWindow` | Game details, cover preview and metadata |
| `ImportLibraryWindow` | Import systems, ROM folders, box art, favorites and play history from LaunchBox, ES-DE or Playnite |
| `FlashOverlayWindow` | Full-screen white flash for screenshots |
| `GlobalStatsWindow` | Play-time statistics per system (with emergency overlay release) |
| `ImageViewerWindow` | Media viewer (covers, snapshots, remote RA badges) |
| `RetroAchievementsWindow` | RA profile, unlocks, completion progress |
| `RetroAchievementsForAGameWindow` | Per-game achievements, rankings, progress |
| `RetroAchievementsSettingsWindow` | RA credentials + per-emulator configuration |
| `RomHistoryWindow` | `history.dat`/`history.xml` text viewer |
| `SetFuzzyMatchingWindow` | Fuzzy-matching threshold slider (70-95%) |
| `SetGamepadDeadZoneWindow` | Gamepad dead-zone sliders + revert confirmation |
| `SetLinksWindow` | Video/info URL templates |
| `SoundConfigurationWindow` | Notification sound picker/preview |
| `SupportWindow` | Bug report / support form |
| `SystemSelectionWindow` | RA system picker (pre-selected guess) |
| `UpdateHistoryWindow` | `WhatsNew.md` markdown viewer |
| `UpdateLogWindow` | Live update-install log |
| `WindowSelectionDialogWindow` | Pick a window to screenshot |
| `MainWindow` | Main application shell |
| `Views/MessageDialogWindow` | Keyed/composed dialog window used by `MessageBoxLibraryService` |
| `InjectConfigWindows/Inject{Emulator}ConfigWindow` ×21 | Emulator settings dialogs (Ares…Yumir) |

All windows are constructed in headless smoke tests (`AvaloniaViewSmokeTests`); the
`RetroAchievements*` windows also have targeted no-credentials/cancellation tests.

## Pages (`Pages/`)

| Page | Purpose |
|---|---|
| `FavoritesPage` | Favorites grid: preview, launch, Delete-key removal, right-click |
| `GlobalSearchPage` | Cross-system search (filters, relevance sort, cancel) |
| `PlayHistoryPage` | History table with sorting, launch-refresh, remove-all |

## ViewModels (`ViewModels/`)

All use **CommunityToolkit.Mvvm** (`ObservableObject` + `[RelayCommand]`).

- **Main:** `MainViewModel` (partials `.Search`, `.RetroAchievements`, `.Navigation`, `.Launching`)
  coordinates view state and navigation. Card building/display titles/favorite and history
  hydration/Show Games filtering live in `GameCardLibraryService`; RetroAchievements hash matching
  lives in `RetroAchievementsGameFilterService`; view-load generation/cancellation and overlay
  ownership live in `ViewLoadCoordinator`.
- **Sections:** `FavoritesSectionViewModel`, `PlayHistorySectionViewModel`,
  `GlobalSearchSectionViewModel`, `SidebarViewModel` (`SidebarSystemItem`),
  `GameCardViewModel`, `FavoriteRowViewModel`.
- **Emulator settings:** `Inject{Emulator}ConfigViewModel` ×21 — each maps `XxxSettings` to fields
  and calls the matching Core `XxxConfigurationService`.
- **RetroAchievements:** `RetroAchievementsViewModel`, `RetroAchievementsSettingsViewModel`.
- **Dialogs:** `AboutViewModel`, `DebugViewModel`, `DosBoxFileSelectionViewModel`,
  `DownloadImagePackViewModel`, `EasyModeViewModel`, `FirstRunWizardViewModel`,
  `FlashOverlayViewModel`, `GlobalStatsViewModel`, `ImageViewerViewModel`, `RomHistoryViewModel`,
  `SetFuzzyMatchingViewModel`, `SetGamepadDeadZoneViewModel`, `SetLinksViewModel`,
  `SoundConfigurationViewModel`, `SupportViewModel`, `SystemSelectionViewModel`,
  `UpdateHistoryViewModel`, `UpdateLogViewModel`, `WindowSelectionDialogViewModel`.
  `ImportLibraryWindow` uses code-behind for its file-picker/preview/import flow and the Core
  readers.

## UI services (`Services/`)

| Area | Services |
|---|---|
| Avalonia adapters | `AvaloniaDispatcherService` (`IDispatcherService`), `AvaloniaExternalLinkService`, `AvaloniaApplicationRecoveryService`, `AvaloniaFilePickerService`, `AvaloniaResourceProvider`, `AvaloniaWindowContext`, `MessageBoxLibraryService` (`IUserDialogService` + `IUserDialogAvailability`), `AvaloniaApplicationLifetime` |
| Loading / view load | `AvaloniaLoadingOverlayService` (reference-counted), `ViewLoadCoordinator`, `OperationGeneration` |
| Game loading / scanning | `GameScannerService` (isolated per-store scanners under `GameScan/` for Windows, Linux and macOS), `AvaloniaGameCacheService`, `AvaloniaGameFileLoadingOrchestrator`, `AvaloniaGameFileWatcherService`, `IconExtractor`, `StoreShortcutWriter`, `SteamVdfParser`, `SteamArtworkConverter` |
| Game cards / filters | `GameCardLibraryService`, `AvaloniaGameFilterService`, `FindCoverImageService` wrapper, `CoverImageLoader` |
| Launcher | `LauncherService` (`.DirectLaunch`, `.LaunchRegularEmulator`, `.Helpers`), `EmulatorArgumentBuilder`, `EmulatorPreflightValidator`, `EmulatorExitAnalyzer`, `CommandLineSplitter`, launch strategies under `GameLauncher/Strategies` |
| Context menu | `AvaloniaContextMenuService`, `AvaloniaContextMenuFunctions`, `GameContextMenuCoordinator`, `GameContextMenuCallbacks` |
| Menus / navigation | `ThemeMenuCoordinator`, `AvaloniaThemeService`, `SystemSelectionGridBuilder`, `AvaloniaSystemSelectionOrchestratorService`, `UiResetService`, `AvaloniaPaginationService`, `AvaloniaUpdateStatusBarService` |
| Persistence / app state | `SystemManagerService`, `FavoritesManager`, `PlayHistoryManager`, `SettingsDatabase/AvaloniaLegacyMigrator`, `FrontendImportService`, `WindowBoundsStore` |
| RetroAchievements | `RetroAchievementsService`, `RetroAchievementsManager`, `RetroAchievementsHashScanner`, `RetroAchievementsGameFilterService` |
| Screenshots / input / tray | `AvaloniaGlobalHotkeyService` (`IGlobalHotkeyService`), `AvaloniaActiveWindowScreenshotService`, `AvaloniaSelectedWindowScreenshotService`, `GamepadNavigationService`, `AvaloniaTrayIconManager` |
| Usage stats | `ApplicationStats` (via `OperationResult`) |

Platform-specific behavior is behind interfaces/adapters (`IGlobalHotkeyService`,
`IActiveWindowScreenshotService`, `ISelectedWindowScreenshotService`, `IPlatformCapabilities`,
`IExternalLinkService`, `IApplicationRecoveryService`) with no-op/unsupported fallbacks on other
platforms; `#if WINDOWS` is confined to approved platform adapter/composition files.

## Dialogs

Callers use the keyed/composed `IUserDialogService` contract (`UserDialogRequest`,
`UserDialogText`) with localization keys; workflow coordinators live in
`SimpleLauncher.Core/Services/Dialogs/` (launch errors, downloads/extraction, configuration
injection, emulator help, updates, recovery and mount/Dokan prompts). `MessageBoxLibraryService`
resolves localization, picks the active owner window on the UI thread and shows
`MessageDialogWindow`; `IUserDialogAvailability` lets recovery prompts skip when no dialog owner
exists. `RecoveryDialogCoordinator` treats any non-Yes answer (No, Cancel, Escape or closing the
dialog) as shutdown for missing-required-files and corrupt-mame.dat prompts.

## Themes & language

- **Themes:** Light, Dark, Adaptive (follows the OS light/dark setting), High Contrast and
  Midnight, applied through `AvaloniaThemeService`/`ThemeMenuCoordinator`; accent colors are
  selectable and persisted.
- **Languages (18):** shared JSON packs in `SimpleLauncher.Core\Localization\strings.{code}.json`
  (2,701 keys each, full key parity), embedded as manifest resources in the Avalonia app and
  loaded by `LocalizationService`. Language changes are persisted and applied at startup; the
  `--language` startup switch overrides the saved value for one run.

## Related docs

- [04 - Architecture](04-architecture.md)
- [05 - Configuration](05-configuration.md)
- [07 - Core Services](07-core-services.md)
- [13 - Logging & Debug](13-logging-and-debug.md)
- [manual-tests.md](manual-tests.md) — the UI items that still need manual testing
