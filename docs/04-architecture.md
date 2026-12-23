# 04 - Architecture

> Layers, dependency injection, startup/shutdown lifecycle, host-interface pattern, MVVM.
>
> **Archive note:** the frozen WPF reference documented throughout the WPF-specific sections
> below was removed from `master` and preserved at tag `wpf-reference-archive`. The active
> shipped application is `SimpleLauncher.Avalonia`; shared runtime assets live in `SharedAssets`.
> Related: [02 — Projects & Solution](02-projects-and-solution.md) · [05 — Configuration](05-configuration.md)

## Layer overview

```mermaid
flowchart TB
    subgraph App [SimpleLauncher — WPF app]
        V[Windows / Pages / Views]
        VM[ViewModels]
        US[UI services & orchestrators]
        LH[Launch handlers / scanners / RA]
        DI[App.xaml.cs — DI composition root]
    end
    subgraph Core [SimpleLauncher.Core]
        S[Services]
        M[Models]
        I[Interfaces]
    end
    subgraph Infra [Infrastructure]
        OS[Emulators, Dokan, CHDMounter, PowerShell, 7za, chdman…]
        HTTP[RetroAchievements / ParameterResolver / Stats / GitHub APIs]
        FS[settings.dat, system.xml, legacy *.dat/.xml, tools\\ payloads]
    end
    V --> VM --> US
    US --> S
    LH --> S
    DI --> V & VM & US & LH
    S --> Infra
    S --> I
    I --> US & LH
```

The rule of thumb: **Core knows nothing about WPF windows** — it exposes services and interfaces; the app implements host interfaces and binds them via `Initialize(host)`.

## Dependency injection

> **Shipped Avalonia app:** the active DI registrations live in
> `SimpleLauncher.Avalonia\Composition\AvaloniaServiceRegistration.cs` (called from
> `App.axaml.cs`); `AsyncResourceScope` in Core owns launch cleanup for temporary extraction
> directories and mounted drives. The WPF details below describe the frozen reference app.

- **Composition root:** `SimpleLauncher\App.xaml.cs`. Config is built first (`ConfigurationBuilder().AddJsonFile("appsettings.json")`, `App.xaml.cs:108-112`), then ~200 registrations, then `BuildServiceProvider(ValidateOnBuild = true)` (`App.xaml.cs:491`).
- **Access pattern:** `App.ServiceProvider` is a public static `IServiceProvider` (`App.xaml.cs:89`); windows/VMs resolve on demand with `App.ServiceProvider.GetRequiredService<T>()` (e.g. `MainWindow.xaml.cs:319`, `EasyModeWindow` at `MainWindow.xaml.cs:416`).

### Registration groups (summary, all in `App.xaml.cs`)

| Group | Lines | Examples |
|---|---|---|
| HTTP clients (named, via `AddHttpClient`) | 141–201 | `LogErrorsClient`, `StatsClient`, `UpdateCheckerClient`, `SupportWindowClient`, `RetroAchievementsClient` (30 s), `GameImageClient` (20 s), `EasyModeClient`, `GameClassificationClient` (30 s), `ParameterResolverClient` (60 s), `DownloadClient` (Polly: 5 retries, 5-min handler lifetime) |
| Managers & infrastructure (singleton) | 204–259 | `IConfiguration`, `IMemoryCache`, Serilog `ILogger`, `ICredentialProtector→WindowsCredentialProtector`, `SettingsManagerService` (factory + `Load()`), `CheckForUpdatesService`, `QuitSimpleLauncher`, `ReinstallSimpleLauncher`, `GameLauncherService`, `IExtractionService`, mount services, `FavoritesManager`/`PlayHistoryManager`/`RetroAchievementsManager` (factories) |
| Game platform scanners (singleton) | 261–274 | 11 × `IGamePlatformScanner` + `GameScannerService` + `ISteamVdfParser`, `IIconExtractor` |
| UI services (singleton) | 275–303 | `ThemeMenuService`, `LanguageMenuService`, `LoadingOverlayService`, `StartupInitializationService`, `GameListUiService`, `GameFileWatcherService`, `MenuActionHandlerService`, `IUpdateStatusBar`, `IMenuCheckMarkService`, `IUiResetService`, `IFindCoverImageService`, `IImageLoader→WpfImageLoader`… |
| WPF platform + orchestrators (singleton) | 306–356 | `IMessageDialogService`, `IResourceProvider`, `IDispatcherService`, `IFilePickerService`, `IApplicationLifetime`, `IMessageBoxLibraryService`, `IParameterResolverService`, `IUiOrchestrator`, `IGameItemRenderService`, `IRetroAchievementsHasherTool`, `ISystemSelectionOrchestrator`, `IGameFileLoadingOrchestrator`, `IDiscConverter`, `IAudioInputService`, `IApplicationLifecycleService`, `IMenuOrchestrator`, `IGameBrowserService`, hotkey + screenshot services |
| Emulator config handlers (singleton) | 445–465 | 21 × `IEmulatorConfigHandler` (Ares…Yumir) |
| Launch strategies (singleton) | 468–475 | 8 × `ILaunchStrategy` (Default, DOSBox, CommanderGenius, ChdToCue, ChdMount, PbpToCue, XisoMount, ZipMount) |
| Transient | 229, 359–397, 400–442 | `DownloadManager`; 44 ViewModels (incl. 21 `Inject*ConfigViewModel`); 43 windows (incl. `MainWindow`, `EasyModeWindow`, 21 `Inject*ConfigWindow`) |

### Host-interface pattern

Plain services are **not** given a window reference in the constructor. Instead:

```csharp
service.Initialize(host);   // host = the MainWindow (or an orchestrator) implementing the host interface
```

Examples (all interfaces in `SimpleLauncher\Interfaces\`):

| Interface | Implemented by | Consumed by |
|---|---|---|
| `IUiOrchestratorHost` | MainWindow | `UiOrchestratorService` (which also implements `ILoadingOverlayHost`/`IGameListUiHost` proxies) |
| `IMenuCheckMarkHost` | MainWindow (partial `MenuCheckMarkHost.cs`) | `MenuCheckMarkService` |
| `IUiResetHost` | MainWindow | `UiResetService` |
| `IStatusBarHost` | MainWindow | `UpdateStatusBarService` |
| `IStartupInitializationHost` | MainWindow | `StartupInitializationService` |
| `IThemeMenuHost` / `ILanguageMenuHost` | MainWindow | `ThemeMenuService` / `LanguageMenuService` |
| `IGameFileLoadingHost`, `IGameItemRenderHost`, `ISystemSelectionHost`, `IMenuActionHost`, `IMenuOrchestratorHost` | MainWindow partials | loading/render/system-selection/menu orchestrators |
| `IWindowContext` | `WpfWindowContext` (ad-hoc via `WpfWindowContext.FromMainWindow(window)`, not DI-registered) | `GameLauncherService` |

`MainWindow` implements 10 host interfaces and is wired in its constructor (`MainWindow.xaml.cs:252-256`): `UiOrchestratorService.Initialize(this)`, `_gameBrowser.Initialize(this, this, this)`, `_menuOrchestrator.Initialize(...)`, `UiResetService.Initialize(this)`, `UpdateStatusBarService.Initialize(this)`.

## Startup sequence (`App.OnStartup`, `App.xaml.cs:102-669`)

```mermaid
sequenceDiagram
    participant App as App.OnStartup
    participant SP as ServiceProvider
    participant MW as MainWindow
    App->>App: Global exception handlers, -debug arg
    App->>App: Build config (appsettings.json)
    App->>App: Serilog bootstrap (file sink + DebugWindowSink + BugReportApiSink)
    App->>App: Register DI (ValidateOnBuild)
    App->>App: Temp-folder check → abort if running from %TEMP%
    App->>SP: BuildServiceProvider
    App->>App: Fire-and-forget CleanupTrash + CleanupTempFiles
    App->>App: Single-instance Mutex + EventWaitHandle shared with the Avalonia app (skipped with --restarting)
    App->>App: ApplyTheme + ApplyLanguage from settings
    App->>MW: new MainWindow() via DI → Show()
    App->>App: -debug → DebugWindow; -whatsnew → UpdateHistoryWindow
    App->>App: Fire-and-forget usage stats
    MW->>MW: OnLoadedAsync → StartupInitializationService.InitializeAsync + HandleLoadedAsync
```

The shared single-instance guard lives in `SimpleLauncher.Core/SingleInstance.cs`: the shipped app and the WPF reference use
the same named mutex + event, plus a per-user lock file that is authoritative on every platform.
Launching a second copy of **either** app signals the running instance (which restores and
foregrounds its window) and then exits immediately — including a WPF copy launched while the
Avalonia app is running, and vice versa. `--restarting` bypasses the guard so the
update/reinstall restart cannot be mistaken for a second launch.

The named mutex is created and acquired **only** by the instance that is allowed to run (the
lock-file winner, or the fallback when the lock file is unavailable), and it is released only by
the thread that owns it. A process that already lost the lock-file race no longer creates or
disposes an owned mutex, so a simultaneous double launch cannot leave the winner with an
abandoned mutex that throws `ApplicationException` on exit (#68430).

**Loading-overlay invariant (shipped app and WPF reference):** every `SetLoadingState(true)` / overlay-show call must
be paired with a close **inside a `finally`**, so exceptions and early returns can never leave the
overlay stuck. `LoadingOverlayService`/`AvaloniaLoadingOverlayService` are reference-counted, so
shows and closes must stay balanced even when a flow advances the message text through several
stages (mounting → extracting → launching): the launch pipeline owns one show for the whole
operation, stage messages use either a balanced nested show/hide pair or the status bar, and the
window/view-model-level overlays (`EasyModeWindow`, `EditSystemWindow`, `RetroAchievements*`,
`DownloadImagePack`, `Support`) close theirs in `finally` as well. Multi-load windows additionally
guard the close with a load generation so a stale load cannot clear a newer load's overlay.

`StartupInitializationService.InitializeAsync` (`Services\StartupInitialization\StartupInitializationService.cs:59-72`) order:
1. Status-bar timer (`StatusBarTimeoutSeconds`, default 3 s) — `:74-88`
2. Theme/language menu state — `:90-98`
3. UI initial state ("No system selected", view mode) — `:100-109`
4. **Write-access check** on base dir → `MoveToWritableFolderMessageBoxAsync` — `:111-118`
5. Pagination defaults — `:120-124`
6. **Tray icon** — `:126-137`
7. **Required-files check** (`CheckForRequiredFilesService`) — `:139-150`
8. Overlay-button checkmarks — `:152-158`
9. **Gamepad controller** start/stop per settings — `:160-175`

`HandleLoadedAsync` (`MainWindow.xaml.cs:350-430`):
1. `DisplaySystemSelectionScreenAsync` — `:354`
2. **Silent update check** (GitHub `releases/latest`, `CheckForUpdatesService.cs:89-143`) — `:368`
3. Usage stats call — `:370`
4. **First-run flow**: if `system.xml` has no systems → loading overlay "Scanning for games..." → all registered store scanners run in parallel (`GameScannerService.cs`) → if still empty → **FirstRunWizardWindow** (Welcome → Add System → Finish). The Add System step hosts the same `EasyModeView`/`EasyModeViewModel` as the standalone `EasyModeWindow`; Back/Next/Skip, step progress, download progress/cancel and an error banner come from the shared `FirstRunWizardState` (`SimpleLauncher.Core\Services\FirstRun`). A successful add reloads the system list; Skip finishes without one. The Windows scanners read the registry; Linux uses Steam/Heroic/Lutris/desktop entries; macOS uses Steam/Epic/GOG manifests, native `.app` bundles and CrossOver bottles. The resulting system is named **Microsoft Windows**, **Linux** or **macOS**.

## Shutdown & close lifecycle

- `MainWindow_Closing` (`MainWindow.CloseWindowEvents.cs:14-45`): defers close until settings are saved; unsubscribes events; disposes watchers/hotkey/tray/CHD mounter.
- **Minimize-to-tray** hides the window (`:49`); tray menu provides Open / Minimize to Tray / Debug Window / Exit.
- `QuitSimpleLauncher` / `ReinstallSimpleLauncher` handle restart/update/reinstall (see [16 — Updater](16-updater.md)).

## MVVM

- **CommunityToolkit.Mvvm 8.4.2**: ViewModels derive from `ObservableObject`, commands from `[RelayCommand]` (source generators) — e.g. `SystemSelectionViewModel`.
- 44 ViewModels registered transient; windows resolve them and set `DataContext`.
- `IWindowContext` decouples the launcher from `MainWindow` (`Services\WpfServices\WpfWindowContext.cs:10`).

## Related docs

- [02 — Projects & Solution](02-projects-and-solution.md)
- [05 — Configuration](05-configuration.md)
- [07 — Core Services](07-core-services.md)
- [08 — UI Layer](08-ui-layer.md)
