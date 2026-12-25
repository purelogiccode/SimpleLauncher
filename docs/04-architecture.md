# 04 - Architecture

> Layers, dependency injection, startup/shutdown lifecycle, host-interface pattern, MVVM.
>
> **Active app:** `SimpleLauncher.Avalonia` (Windows, Linux and macOS). The frozen WPF reference
> was removed from `master` and preserved at tag `wpf-reference-archive`; it is not in the source
> tree, solution, CI or release bundles. Shared runtime assets live in `SharedAssets/`.
> Related: [02 - Projects & Solution](02-projects-and-solution.md) - [05 - Configuration](05-configuration.md)

## Layer overview

```mermaid
flowchart TB
    subgraph App [SimpleLauncher.Avalonia]
        V[Windows / Views]
        VM[ViewModels]
        US[UI services and orchestrators]
        LH[Launch handlers / scanners / RetroAchievements]
        COMP[Composition: DI, startup, logging, shutdown]
    end
    subgraph Core [SimpleLauncher.Core]
        S[Services]
        M[Models]
        I[Interfaces]
    end
    subgraph Diagnostics [SimpleLauncher.Diagnostics]
        D[Bug-report sink, log paths, OS details]
    end
    subgraph Infra [Infrastructure]
        OS[Emulators, Dokan, FUSE, bundled tools, storefronts]
        HTTP[RetroAchievements / ParameterResolver / Stats / GitHub APIs]
        FS[settings.dat, legacy XML/dat files, covers, tools payloads]
    end
    V --> VM --> US
    US --> S
    LH --> S
    COMP --> V & VM & US & LH
    S --> Infra
    S --> I
    I --> US & LH
    S --> D
```

**Core is UI-agnostic:** it owns services, models and contracts and never imports Avalonia or
WPF namespaces (enforced by `ArchitectureGuardTests.CoreSourcesDoNotImportUiFrameworks`).
The Avalonia app implements the host interfaces and platform adapters, and owns the composition
root. `SimpleLauncher.Diagnostics` has no project references and is shared by the app, updater and
tools.

## Dependency injection

- **Composition root:** `SimpleLauncher.Avalonia/Composition/AvaloniaServiceRegistration.cs`,
  called from `App.axaml.cs`. Configuration is built from `appsettings.json`, Serilog and the
  bug-report sink are configured by `Composition/AppLogging.cs`, then the provider is built with
  `ValidateOnBuild = true` and `ValidateScopes = true`.
- **Access pattern:** dependencies are injected through constructors. `App.ServiceProvider`
  fallbacks are restricted to XAML parse-time converters/markup extensions
  (`ArchitectureGuardTests.AppServiceProviderLookupsAreLimitedToXamlBoundaries`). Windows that
  create child dialogs receive an injected `IServiceProvider` rather than looking up the global
  one.
- **Service lifetimes:** stateful services, caches, scanners, mount services, platform adapters
  and `BackgroundTaskTracker` are singletons; windows and their ViewModels (including the 21
  `Inject*` configuration dialogs) are transient. `DownloadManager` is transient because each
  download flow owns its progress/cancellation state.
- **Cross-cutting seams:**
  - `IAppDataStore` (`Core/Services/UnifiedSettings`) is the storage boundary for settings,
    systems, emulator settings, favorites, play history and play times. `UnifiedSettingsDatabase`
    stays internal and is the only direct SQLite caller.
  - `IUserDialogService` + `UserDialogRequest`/`UserDialogText` (`Core/Interfaces`, `Core/Models`)
    is the keyed/composed dialog contract. Dialog workflow coordinators live in
    `Core/Services/Dialogs`; the Avalonia adapter (`MessageBoxLibraryService`) only resolves
    localization and shows windows.
  - `ILogger` (Serilog) is injected into services, windows and ViewModels. Core static helpers
    accept optional logger seams. Static `Log.*` calls are confined to composition/bootstrap and
    a small allowlist of static XAML helpers (`ArchitectureGuardTests`).
  - `TimeProvider` is registered in DI and injected into timing-sensitive seams (launch sessions,
    play history, gamepad repeat/reconnect timing, system-image cache lifetime).
  - `IPlatformCapabilities` (`Core/Interfaces`) exposes platform identity, Dokan/FUSE mount
    availability and filesystem case sensitivity. Mount services and strategies consume it
    instead of probing the OS/driver directly.
  - `IDispatcherService` (`Invoke`, `InvokeAsync`, `CheckAccess`, `Post`) keeps UI-thread
    marshaling explicit; ViewModels and UI services use it instead of `Dispatcher.UIThread`.
  - `IExternalLinkService` and `IApplicationRecoveryService` keep shell URL/folder launching and
    updater/shutdown actions behind platform adapters.
- **Resource lifetime:** `AsyncResourceScope` releases cleanup actions in reverse order with
  fault isolation; `LaunchSession` layers launch timing and temp/mount ownership on top.
  `BackgroundTaskTracker` tracks background operations and cancels/drains them during shutdown.
  `OperationGeneration` + `ViewLoadCoordinator` suppress stale async view loads and own the
  loading-overlay reference.

## Host-interface pattern

Plain services do not hold a window reference. They are initialized with a host interface that
the Avalonia window or orchestrator implements:

| Interface | Implemented by | Consumed by |
|---|---|---|
| `ISystemSelectionHost` | `MainWindow` | `AvaloniaSystemSelectionOrchestratorService` |
| `IAvaloniaLoadingOverlayHost` | `MainWindow` | `AvaloniaLoadingOverlayService` |
| `IAvaloniaStatusBarHost` | `MainWindow` | `AvaloniaUpdateStatusBarService` |
| `IUiResetHost` | `MainWindow` (`MainWindow.UIResetHost.cs`) | `UiResetService` |
| `IPaginationHost` | `MainWindow` | `AvaloniaPaginationService` |
| `IWindowContext` | `AvaloniaWindowContext` (DI singleton) | launcher, dialog and external-link services |
| `ILaunchFeedback` | launch loading-state provider | Commander Genius/launch feedback toasts |

`MainWindow` is split into focused partials (see [08 - UI Layer](08-ui-layer.md)) so the main
file keeps layout, wiring and window lifecycle.

## Startup sequence

`App.OnFrameworkInitializationCompleted` (`App.axaml.cs`):

1. Skip design-time/previewer runs; detect a temporary-extraction launch (WinRAR/7-Zip) and show
   the blocking warning instead of starting normally.
2. Register global exception handlers and parse `-debug`, `-whatsnew` and `--restarting`.
3. Enforce the single-instance guard (`SimpleLauncher.Core/SingleInstance.cs`): per-user lock file
   is authoritative on every platform, plus the named mutex/event shared with legacy WPF installs.
   A second instance signals the first to foreground its window and exits.
4. Build configuration, configure Serilog and the bug-report sink (`AppLogging.Configure`), build
   the validated DI provider, then create `StartupOrchestrator`.
5. `StartupOrchestrator.RunPreUiStartup`:
   - one-time legacy migration via `AvaloniaLegacyMigrator.EnsureMigrated`;
   - resolve `LocalizationService` and apply the saved or `--language` startup language;
   - initialize `BugReportApiSink` with DI services;
   - start background cleanup of temp/trash files through `BackgroundTaskTracker`.
6. `StartupOrchestrator.RunUiStartup`:
   - resolve and show `MainWindow`; open `DebugWindow` with `-debug`;
   - initialize the F8 hotkey and screenshot adapters (`IsSupported`/`IsRegistered`), tray icon;
   - wire status-bar timeout and pagination-reset events, then start the startup sequence on the
     UI thread: play-history migration, startup initialization (status-bar timer, write-access
     check, pagination defaults, gamepad start/stop, required-files check, MAME data failure
     notice), tracked usage/application stats calls, and the silent update check;
   - show `UpdateHistoryWindow` for `-whatsnew`.
7. Call `base.OnFrameworkInitializationCompleted()` and apply the saved base theme/accent color
   (`StartupOrchestrator.ApplyTheme`).

The startup sequence is intentionally UI-thread-affine: its continuations create dialogs/windows
and update Avalonia controls. Only genuine background subtasks (cleanup, usage stats,
application stats) go through `BackgroundTaskTracker.Run` (which executes on the thread pool).

`MainWindow.Window_Opened` loads the system list without scanning ROM counts, runs the first-run
store scan/wizard when no systems exist, and shows the system-selection grid. ROM counts, file
watchers and library scans start after a system (or All Games) is opened.

## Shutdown & close lifecycle

- `MainWindow.Window_Closing` cancels and disposes the UI-reset token and persists window bounds
  atomically through `WindowBoundsStore` (Core `AtomicFileWriter`).
- `MainWindow.Closed` unsubscribes ViewModel/watcher/input handlers, detaches gamepad navigation,
  stops the gamepad and file watcher, kills lingering CHD/ZIP mount processes, and starts a
  bounded shutdown watchdog.
- `App.Dispose` runs `ShutdownCoordinator.Shutdown()`:
  1. `BackgroundTaskTracker.CancelAndWait(5 s)`;
  2. dispose the tray icon;
  3. cancel and bounded-wait any RetroAchievements hash scan (`CancelScanAndWaitAsync`);
  4. stop/dispose the gamepad controller, dispose the file watcher and debug window;
  5. `Log.CloseAndFlush()`;
  6. release the single-instance mutex/event/lock file.
- Individual cleanup failures are logged at Debug and never prevent later steps.

## Loading-overlay invariant

Every `SetLoadingState(true)` / overlay-show call must be paired with a close inside a `finally`,
so exceptions and early returns cannot leave the overlay stuck. `AvaloniaLoadingOverlayService`
is reference-counted, so shows and closes stay balanced even when a flow advances the message text
through stages (mounting -> extracting -> launching). Multi-load windows guard their close with a
load generation (`ViewLoadCoordinator`/`OperationGeneration`) so stale work cannot clear a newer
load's overlay.

## MVVM

- **CommunityToolkit.Mvvm 8.4.2**: ViewModels derive from `ObservableObject`; commands use
  `[RelayCommand]` source generators.
- `MainViewModel` coordinates view state and navigation; card building, display titles,
  favorites/play-history hydration and Show Games filtering live in `GameCardLibraryService`;
  RetroAchievements hash matching lives in `RetroAchievementsGameFilterService`; feature methods
  live in `MainViewModel.Search.cs`, `.RetroAchievements.cs`, `.Navigation.cs`, and
  `.Launching.cs`.
- `MainWindow` is split into `.Lifecycle.cs`, `.SystemSelection.cs`, `.GameGrid.cs`,
  `.Navigation.cs`, `.Menu.cs`, `.ToolsMenu.cs`, `.QuickActions.cs`, `.GameCards.cs`,
  `.PageSections.cs`, `.Toast.cs`, `.UIResetHost.cs`, `.LoadingOverlayHost.cs`, and
  `.SystemSelectionHost.cs`.
- `EditSystemWindow` delegates pure rules to `Services/SystemEditor/SystemEditorInput.cs` and is
  split into loading, actions, pickers, parameters, save and validation partials.

## Related docs

- [02 - Projects & Solution](02-projects-and-solution.md)
- [05 - Configuration](05-configuration.md)
- [07 - Core Services](07-core-services.md)
- [08 - UI Layer](08-ui-layer.md)
- [15 - Development](15-development.md)
