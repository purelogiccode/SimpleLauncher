# Simple Launcher — Architecture Improvement Plan

Goal: make Simple Launcher more reliable, easier to test, and easier to maintain without a risky big-bang rewrite.

Status markers:

- `[x]` already in place / preserve
- `[ ]` improvement to implement

## Current strengths to preserve

- [x] Keep `SimpleLauncher.Core` as the home for shared, mostly UI-agnostic business logic.
- [x] Keep `SimpleLauncher.Diagnostics` as the shared logging and bug-report layer.
- [x] Keep named `HttpClient` registrations with explicit timeout/resilience configuration.
- [x] Keep strategy-based launching (`ILaunchStrategy`) and scanner/import interfaces.
- [x] Keep shared localization packs with key-parity tests.
- [x] Keep the bug-report policy: expected user/environment conditions at `Information`, genuine defects at `Warning`+.
- [x] Keep the fast `SimpleLauncher.Avalonia.Tests` suite and the separated slow suite.
- [x] Keep existing accessibility, version consistency, localization, and regression guards.

## 1. Centralize build and dependency metadata

- [x] Add `Directory.Packages.props` and enable Central Package Management so each NuGet package has one version for the solution.
- [x] Remove duplicate `Version` attributes from individual active `.csproj` files and reference central package versions.
- [x] Add `Directory.Build.props` for shared build settings: nullable, language version, common properties, documentation generation, neutral language.
- [ ] Centralize the canonical application version in one imported props file instead of duplicating it across Avalonia, Core, Diagnostics, Updater, and manifests. *(Deferred: `AGENTS.md` designates `SimpleLauncher.Avalonia.csproj` as the canonical source consumed by packaging scripts and `VersionConsistencyTests`; moving it requires coordinated script/test migration.)*
- [x] Keep version-consistency tests as a safety net while the canonical version remains in `SimpleLauncher.Avalonia.csproj`.
- [x] Pin the .NET SDK in `global.json` so local and CI builds use the same toolchain.
- [x] Review shared/duplicated analyzer settings so warnings are enforced consistently across projects.

## 2. Retire the frozen WPF reference from the active tree

- [x] Move the frozen `SimpleLauncher/` WPF reference app and `SimpleLauncher.Wpf.Reference.sln` to archive tag `wpf-reference-archive` and remove them from `master`.
- [x] Move shared non-WPF runtime assets out of `SimpleLauncher/` into `SharedAssets/` and update csproj/scripts/workflows/tests.
- [x] Stop Dependabot, analysis, and contributor attention from being spent on the frozen WPF project.
- [x] Remove duplicated WPF-only source infrastructure from the active tree (ignored local `bin`/`obj` folders were left untouched).
- [x] Update architecture and project documentation to describe the Avalonia app as the single shipped application and record the archive tag.
- [x] Ensure migration notes clearly record where the frozen WPF reference can be found (`wpf-reference-archive` tag, README/AGENTS/docs).

## 3. Replace ambient/static dependencies with explicit injection

- [x] Reduce direct `App.ServiceProvider` lookups (down from ~98 to 3 fallback lookups in XAML converters/`TranslateExtension`; four are comments) by injecting dependencies through constructors.
- [x] Remove service-locator dependencies from `ApplicationStats`, `SoundConfigurationWindow`/`SoundConfigurationViewModel`, `AboutWindow`, `AvaloniaCheckForUpdatesService` (injected `IServiceProvider`), `MessageBoxLibraryService`, `MainWindow`, `GameDetailWindow`, `AvaloniaContextMenuFunctions`, `AvaloniaContextMenuService`, `DosBoxLaunchStrategy`, `MainViewModel`, `RetroAchievementsSettingsWindow`, `DebugWindow`, `AvaloniaTrayIconManager`, `MessageDialogWindow`, `RetroAchievementsWindow`, `RetroAchievementsForAGameWindow`, `EasyModeView`/`EasyModeWindow`, `FirstRunWizardWindow`, and two localization lookups in `MessageBoxLibraryService`.
- [x] Allow service-locator access only in the composition root or unavoidable UI/view-creation boundaries. *(Remaining `App.ServiceProvider` fallbacks are limited to XAML parse-time/static value converters; windows receive dependencies and an `IServiceProvider` through constructors for child-dialog creation. Guarded by `ArchitectureGuardTests.AppServiceProviderLookupsAreLimitedToXamlBoundaries`.)*
- [x] Extract dependency registration from `App.axaml.cs` into `Composition/AvaloniaServiceRegistration.cs`.
- [x] Extract startup sequencing from `App.axaml.cs` into `Composition/StartupOrchestrator.cs` (pre-UI migration/language/sink/cleanup and desktop UI lifecycle startup).
- [x] Extract shutdown/cleanup from `App.axaml.cs` into `Composition/ShutdownCoordinator.cs`.
- [x] Extract Serilog/bug-sink setup into `Composition/AppLogging.cs` and launch-language parsing into `Composition/StartupArguments.cs`.
- [x] Enable and maintain `ValidateOnBuild` and `ValidateScopes` so DI misconfiguration fails at startup (added `ArchitectureGuardTests.AvaloniaServiceRegistration_BuildsAValidDependencyGraph`; removed the dead `DataFileLocation` registration it caught).
- [ ] Replace static `Log.Logger` usage in Core and services with injected `ILogger` instances (progress: **Core is now free of static `Log.*` references** — `PathHelper`, `DeleteFiles`, `EmulatorSettingsJson`, `SystemConfigStore`, and `UnifiedSettingsDatabase` accept optional `ILogger` seams, and `CoreSourcesDoNotUseStaticSerilogLogger` guards this boundary. Removed from `DownloadManager`, `CleanSimpleLauncherFolderService`, `RetroAchievementsEmulatorConfiguratorService`, `WindowsCredentialProtector`, `ExtractionService`, `PlaySoundEffects`, `DataFileLocation`, `SettingsManagerService`, `SystemConfigurationWriterService`, `LauncherService`, `MainViewModel` (also replacing its last `IServiceProvider` lookup with injected `IWindowContext`), the ROM-history/batch validators, the Commander Genius/DOSBox strategies, and `WindowScreenshot`. Also injected into `LocalizationService`, `AvaloniaGameCacheService`, `AvaloniaLoadingOverlayService`, `AvaloniaTrayIconManager`, `SystemManagerService`, and `MessageBoxLibraryService`. Also removed `Log.*` from `MainWindow` (~169 calls), windows/views/ViewModels, `FavoritesManager`, `GameContextMenuCallbacks`, `DialogWindowHelper`, and `StartupOrchestrator`. Remaining direct `Log.*` usages are confined to composition/bootstrap code and a few static XAML-boundary bitmap/theme helpers, guarded by `AvaloniaSourcesDoNotUseStaticSerilogLoggerOutsideCompositionAndStaticUiHelpers`).
- [x] Remove or isolate static mutable state such as `AppConstants.InitializeApiKey(...)`; load values through options/services once at startup. *(Replaced with immutable `IApiKeyProvider`/`ApiKeyProvider` registered in DI and decoded from configuration once; `Stats`, `ParameterResolverService`, `BugReportApiSink`, `ApplicationStats`, and `SupportViewModel` consume the provider instead of global state.)*
- [x] Make statics safe for tests: avoid process-wide state that forces test collections to serialize. *(Removed the serialized `StatsApiEnvironment`/`NetworkFailureLogging` collections by eliminating the process-wide API key. Database path, native-library availability, settings-file path, and legacy-migration-seen test seams are now `AsyncLocal`, the serialized `UsesDatabasePathOverride` collection was removed, and `DatabaseOverrideIsolationTests` proves concurrent flows cannot redirect each other; suite duration dropped noticeably.)*

## 4. Break up the largest components

- [ ] Reduce `MainWindow.axaml.cs` (~3,350 lines) by moving user flows and UI orchestration into feature coordinators/ViewModels; keep the view focused on layout, bindings, and window lifecycle. *(Progress: extracted atomic window-bounds persistence into `WindowBoundsStore`, theme menu behavior into `ThemeMenuCoordinator`, and system-selection card/grid construction plus batched background icon decoding into `SystemSelectionGridBuilder`, all with tests/DI wiring; split the menu-bar handlers into `MainWindow.Menu.cs` and moved game context-menu context/callback/reveal/edit-system/details flows into `GameContextMenuCoordinator`, dropping `MainWindow.axaml.cs` to ~1,830 lines (~1,310 lines in the menu partial).)*
- [ ] Reduce `MainViewModel` (~2,000 lines) by splitting feature-specific state and commands. *(Progress: card scanning/building, display-title cleanup, favorite/play-history hydration, and Show Games filtering moved into `GameCardLibraryService`; RetroAchievements hash-scan matching moved into `RetroAchievementsGameFilterService`; view-load generation/cancellation/loading-overlay reference ownership moved into `ViewLoadCoordinator` (run, random-pick, and RA-filter paths share it). `MainViewModel` keeps thin coordination wrappers and dropped to ~1,790 lines.)*
- [ ] Split `LauncherService` (~2,100 lines) into launch preparation, process launch, post-launch handling, and error/dialog coordination. *(Progress: extracted post-exit classification, dialog/AI-fix coordination, and emulator skip-list policy into `EmulatorExitAnalyzer`; extracted argument resolution/ROM fallback into `EmulatorArgumentBuilder` and format/flag pre-flight checks into `EmulatorPreflightValidator`, both covered by `EmulatorLaunchLogicTests`. `LauncherService` was also split into partial files by responsibility (`LauncherService.cs` pipeline/session, `.LaunchRegularEmulator.cs`, `.DirectLaunch.cs`, `.Helpers.cs`), leaving the main file at ~370 lines.)*
- [ ] Split `MountZipFiles` (~1,600 lines) into archive inspection, extracted/mounted path resolution, process orchestration, and cleanup. *(Progress: archive traversal validation, extraction, nested/ScummVM path resolution, mounted-tree ISO lookup, and temp cleanup moved into `ZipArchiveInspector`; the Unix extracted-archive launch fallback (EBOOT/nested/ScummVM flows) moved into `ZipExtractedArchiveLauncher`, covered by `ZipExtractedArchiveLauncherTests`; the three public launch flows now share validation and Windows Dokan process orchestration/cancellation helpers, covered by `MountZipFilesDokanTests`; `MountZipFiles` dropped to ~820 lines.)*
- [ ] Split `SettingsManagerService` (~1,400 lines) around settings access, migration/fallback, and persistence concerns. *(Progress: unified-database exchange, app/emulator settings dictionaries, play-time export/import, reset, and `UpdateSystemPlayTime` moved into `SettingsManagerService.Persistence.cs`; XML load/build moved into `SettingsManagerService.Xml.cs`, validation sets/rules into `SettingsManagerService.Validation.cs`, loading/legacy fallback/credential translation into `SettingsManagerService.Load.cs`, snapshot copy/default reset into `SettingsManagerService.State.cs`, and save orchestration into `SettingsManagerService.Save.cs`; the main file dropped to ~300 lines of fields/properties/construction/disposal.)*
- [ ] Split large UI files such as `EditSystemWindow.axaml.cs` and `AvaloniaCheckForUpdatesService` by responsibility. *(Progress: split `AvaloniaCheckForUpdatesService` into partial files by responsibility — core check flow, `.Versioning.cs`, `.Updater.cs`, and `.AppImage.cs`; extracted `EditSystemWindow` input normalization, path/format validation, emulator-list building, default-folder resolution, and safe image-path resolution into `Services/SystemEditor/SystemEditorInput.cs`, covered by `SystemEditorInputTests`.)*
- [x] Replace the huge per-message `IMessageBoxLibraryService` contract (~1,600 lines) with a smaller localization/dialog abstraction using message keys/templates and arguments. *(Progress: removed 88 dead methods and migrated the 10 "no media" helpers, 19 pure context-menu/extraction/ISO dialogs, 75 pure config-injection/editor/search/validation dialogs, the remaining 31 pure parameterless dialogs, 35 composed/parameterized task dialogs, 16 composed question/result dialogs, 9 launch-error/log-open workflows, 4 download/extraction prompts, 2 configuration-injection permission warnings, the save-settings error, 3 MAME warnings, the Geolith help warning, emulator/core download-link errors, the manual-update/updater-launch prompts, and 9 startup/recovery reinstall-or-shutdown prompts, plus folder-lock, system.xml recovery/shutdown, and mount/Dokan error prompts; added keyed `IUserDialogService` with value-comparable `UserDialogRequest` (localization keys, multi-paragraph templates, format arguments, raw/composed text) and composable `UserDialogText` (`Localized`, `Literal`, `Concat`), implemented by `MessageBoxLibraryService` and registered in DI. Extracted launch-error/log-open workflows into `LaunchErrorDialogCoordinator`, download/extraction/locked-file prompts into `DownloadDialogCoordinator`, configuration-injection warnings into `ConfigurationInjectionDialogCoordinator`, MAME/Geolith help prompts into `EmulatorErrorDialogCoordinator`, manual-update/updater guidance into `UpdateDialogCoordinator`, recovery prompts (including system.xml) into `RecoveryDialogCoordinator`, and mount/Dokan prompts into `MountDialogCoordinator` over `IUserDialogService` with external links supplied by `IExternalLinkService` and host recovery actions supplied by `IApplicationRecoveryService`, with request tests. The 311-method contract was retired entirely (`IMessageBoxLibraryService` removed) and all call sites now use `IUserDialogService`; the implementation shrunk from ~3,680 to ~128 lines. No per-message helpers remain.)*
- [ ] Move localized message templates into the existing JSON localization packs so messages can change without changing interfaces and implementations. *(Progress: keyed dialog requests resolve directly from the shared `strings.*.json` packs, and `DetectMissingResourceStringsTests` scans `UserDialogRequest` factory calls and `UserDialogText.Localized` keys for missing resource strings. Legacy per-message helpers with inline fallback text migrate incrementally.)*
- [x] Keep `MessageBoxLibraryService` implementations small UI adapters rather than message catalogs. *(Progress: removed ~3,550 lines of per-message message catalog code; keyed and composed requests flow through the shared localized dialog path, and the adapter is now ~128 lines with no message-specific workflow helpers.)*
- [ ] Introduce feature folders/modules inside Core as internal boundaries; make `internal` the default and expose only contracts needed by the app and tests. *(Progress: converted 26 Core service helpers/implementations and interfaces that no production project references to `internal`; extracted `DatabaseFileState` into a top-level public contract enum while keeping `UnifiedSettingsDatabase` internal. Core models used for XML/file serialization or exposed through public contracts stay public.)*

## 5. Add an explicit launch-session and resource lifecycle

- [x] Introduce an `AsyncResourceScope` abstraction that owns cleanup actions and releases them in reverse order.
- [x] Layer a `LaunchSession` abstraction on top of `AsyncResourceScope` for launch start timing (`TimeProvider`) and temp-directory/mount resource ownership; adopted by `LauncherService` (`LaunchSessionTests`).
- [x] Register cleanup actions in reverse order and make scope disposal idempotent (`AsyncResourceScopeTests`).
- [x] Implement `IAsyncDisposable` cleanup with fault isolation in `AsyncResourceScope`.
- [x] Refactor `LauncherService` cleanup to use `AsyncResourceScope` for temporary extraction directories and mounted drives.
- [x] Refactor remaining launch strategies and mount services to use the shared resource scope instead of local `try/finally` cleanup (and let `LaunchSession` own child processes/conversions as well). *(Conversion strategies, DOSBox, Commander Genius, ISO mounts, CHD/ZIP mount processes, ZIP extraction fallbacks, and FUSE ZIP mounts now use `LaunchSession`/`AsyncResourceScope`; remaining `finally` blocks in these paths only reset loading UI state or dispose processes owned by `IAsyncDisposable` handles.)*
- [ ] Ensure mount/launch failures, early process exits, and cancellation always release resources. *(Progress: conversion, DOSBox, CHD, and ZIP failures/cancellation now release temp artifacts and mount processes through the scope, with regression tests; `MountRaceTests` exercises early-exit/cleanup races for mount wait helpers and drive handles, the wait helpers and public mount APIs accept bounded timeout/poll/cancellation seams, and pre-cancelled CHD/ZIP/ISO/XISO mounts clean up and throw without dialogs (`MountCancellationTests`); `ExtractionService` cancellation removes only files written by that run plus tracking markers/temp staging without deleting pre-existing user files.)*
- [x] Replace ad-hoc polling loops with a shared cancellable wait/poll helper with explicit timeouts. *(Added `PollingHelper`/`PollResult` with timeout, abort, cancellation, and injectable clock support; migrated FUSE/ISO/CHD/XISO/ZIP mount waits, ZIP drive readiness, and the screenshot window-detection poll. Remaining `Task.Delay` loops are backoff retries or short UI paint delays.)*
- [x] Add tests for common failure races: mount timeout, missing file in mount, process start failure, early process exit, cancellation during extraction/conversion. *(`PollingHelperTests` covers immediate success, polling success, timeout, abort, and cancellation; `ConversionStrategyCleanupTests` covers launch failure and conversion-launch cancellation cleanup; `MountRaceTests` covers FUSE/XISO/CHD wait readiness, timeout diagnostics, missing mount path, early process exit/abort, cancellation, invalid-tool process start failure, and mount-point cleanup when the mount process already exited; `ExtractionServiceTests` covers pre-cancelled extraction, cancellation during lock-retry delay, and cancellation mid-extraction with partial-file cleanup preserving pre-existing files.)*
- [ ] Keep platform differences out of session ownership rules; platforms provide adapters, the session owns the lifecycle. *(Progress: mount backend selection and platform error reporting are now capability-driven through `IPlatformCapabilities`, so strategies/services no longer probe the OS/driver directly.)*

## 6. Make outcome and error classification explicit

- [x] Introduce Core-level result/outcome types (`OperationResult`, `OperationResult<T>`, `OperationOutcome`) with `Success`, `UserError`, `EnvironmentUnavailable`, `ExternalServiceFailure`, and `UnexpectedBug`.
- [x] Add boundary logging helper `OperationLogging.LogOperationResult` (Debug for success, Information for expected outcomes, Error for unexpected bugs).
- [x] Apply `OperationResult` to `Stats` (`CallApiAsync`) and `ApplicationStats` (`CallApplicationStatsAsync`) flows.
- [x] Apply `OperationResult` to `ParameterResolverService` as well (user-error vs external-service/environment failures, boundary logging, outcome tests).
- [x] Log at the operation boundary based on outcome category for migrated flows instead of choosing `Information` vs `Error` ad hoc at each call site.
- [x] Keep exceptions for truly exceptional defects; expected outcomes carry `UnexpectedBug` only for defects and expected categories for user/environment/service conditions.
- [x] Preserve the existing bug-report contract and full environment/inner-exception reporting in `SimpleLauncher.Diagnostics`.
- [x] Add tests asserting outcome categories (`OperationResultTests`, updated stats failure tests) in addition to log-level side effects.
- [ ] Audit remaining existing `catch (Exception)` blocks and migrate them incrementally to outcome-based classification.

## 7. Make persistence a single, versioned boundary

- [x] Define a small `IAppDataStore`/repository layer for settings, systems, favorites, play history, and related user data. *(Added `Core/Services/UnifiedSettings/IAppDataStore.cs` and default `UnifiedSettingsDatabaseStore` covering settings, systems, emulator configs, favorites, play history, per-system play times, backups, and journal cleanup. `SettingsManagerService`, `FavoritesManager`, `PlayHistoryManager`, `SystemConfigurationWriterService`, `SystemManagerService`, the Edit System backup path, and `AvaloniaLegacyMigrator` consume the injected store with the SQLite implementation as default; `AppDataStoreContractTests` round-trip settings, favorites, play history, and system configurations through an in-memory fake. `ArchitectureGuardTests.UnifiedSettingsDatabaseCallsStayBehindIAppDataStore` keeps the SQLite implementation as the only direct caller.)*
- [x] SQLite-backed persistence already has explicit schema versioning (`UnifiedSettingsDatabase.CurrentSchemaVersion`) and in-place structural migrations with newer-schema protection.
- [x] Legacy imports/migrations are isolated behind dedicated migrators (`AvaloniaLegacyMigrator`/`WpfLegacyMigrator`) with regression coverage.
- [x] Centralize atomic file writes (unique temp file + retrying replace, encoding/lines/bytes support) in `SimpleLauncher.Core/Services/FileSystem/AtomicFileWriter.cs`; migrated store/scan writers, system.xml persistence (shared `SystemXmlSerialization`), legacy favorites/play-history/settings saves, all emulator config injectors, the RetroAchievements emulator configurator/hash store, and cover-cache writes.
- [ ] Avoid wrapping every `System.IO` call globally, but route remaining durable app-data writes through the storage boundary. *(Progress: window-bounds persistence now uses `WindowBoundsStore` backed by Core `AtomicFileWriter`, with round-trip/corrupt-file tests; unified-database settings/favorites/play-history reads and writes now flow through `IAppDataStore`; system.xml read/write services share `SystemXmlSerialization` and write through `AtomicFileWriter`, keeping the portable-mode LocalAppData fallback; legacy favorites.dat/playhistory.dat/settings.xml save paths now use `AtomicFileWriter` too, removing duplicated retry/temp loops; all emulator configuration injectors and the RetroAchievements configurator write through `AtomicFileWriter`, guarded by `ArchitectureGuardTests`.)*
- [ ] Keep file-format parsers/writers (XML, JSON, MessagePack, SQLite) behind interfaces so features do not depend on storage details.
- [ ] Add migration, backup, and crash-recovery tests for upgrades from legacy formats.
- [ ] Review remaining direct `File.*` / `Directory.*` usage and classify which should move behind storage/path/tool abstractions versus remain local UI/domain operations. *(Initial classification done: shared atomic writer moved to Core and adopted by system.xml persistence, MAME and all emulator config writers, RA hash store, and cover cache; architecture guards now reject direct durable config/system XML writes there.)*

## 8. Tighten async, concurrency, and background-work ownership

- [ ] Pass `CancellationToken` through all long-running async operations. *(Progress: library view loads own a `CancellationTokenSource` via `ViewLoadCoordinator`; a superseding navigation cancels the in-flight scan, and the token flows through `GameCardLibraryService` into `AvaloniaGameFileLoadingOrchestrator`/`AvaloniaGameCacheService` folder enumeration. Cache scans stop early without caching partial lists (`AvaloniaGameCacheServiceTests`). Mount wait helpers accept cancellation tokens with bounded test seams (`MountRaceTests`). `LaunchContext.CancellationToken` flows from `LauncherService.HandleButtonClickAsync` and `LaunchRegularEmulatorAsync` into extraction and all mount service interfaces/implementations (CHD/ZIP/ISO/XISO) and strategies; cancellation checks happen before process start, propagate into bounded waits, reject the operation without error dialogs, and cleanup process/mount-point resources before rethrowing (`MountCancellationTests`, `MountRaceTests`). `IExtractionService`/`ExtractionService` accept optional cancellation tokens on both extraction APIs, check them through path validation/SharpCompress entry copies/lock-retry waits/7za process waits, and clean up only files written by the cancelled run plus tracking markers/temp staging; the RetroAchievements hash scanner forwards its scan token to archive extraction. Remaining long-running direct process launches/store scans still need token plumbing.)*
- [ ] Add an operation/generation scope for loads and UI refreshes so stale async work cannot overwrite newer state. *(Progress: added Core's thread-safe `OperationGeneration` (`Next`/`Invalidate`/`IsCurrent`) and adopted it via `ViewLoadCoordinator` for `MainViewModel` view loads (including random pick and the RetroAchievements filter), both RetroAchievements windows, `CoverImageLoader` cache invalidation, and the Favorites/Play History section view models (stale loads skip publishing rows/clearing the newer spinner; `FavoritesSectionViewModelTests` covers blocking-load superseding); remaining UI refresh paths can reuse it.)*
- [x] Track startup/background fire-and-forget work through `BackgroundTaskTracker` so shutdown cancels and drains it (`BackgroundTaskTrackerTests`; used by `StartupOrchestrator` and `ShutdownCoordinator`).
- [ ] Keep explicit UI dispatch boundaries (`IDispatcherService`) and never block the UI thread.
- [ ] Audit `Thread.Sleep`/`Task.Delay` usage and replace polling delays with cancellable waits/timeouts where practical.
- [ ] Keep ownership rules for background threads explicit (for example audio playback) and ensure `Dispose` never joins a blocked thread.
- [ ] Add tests for cancellation, shutdown with in-flight work, and stale-load suppression. *(Progress: `AvaloniaGameCacheServiceTests` covers cancellation mid-enumeration/pre-cancelled tokens without caching partial lists; `ViewLoadCoordinatorTests` covers overlay show/hide, superseding cancellation, stale-result suppression, lease idempotence, and RA superseding without overlay acquisition; `MainViewModelQuickActionsTests` cover integrated superseded-view overlay release and stale-load suppression; `FavoritesSectionViewModelTests` covers stale Favorites/Play History loads not overwriting newer rows or clearing the newer spinner.)*

## 9. Separate platform adapters cleanly

- [ ] Keep platform-neutral domain contracts in Core and move platform-specific behavior behind adapters for Windows, Linux, and macOS.
- [ ] Extract adapters for process launching, filesystem/mount behavior, audio, gamepad input, credential protection, hotkeys, screenshots, and store scanning. *(Progress: `GamePadController` now defers Windows XInput/DirectInput hardware initialization to `StartAsync`, so constructing the controller or test doubles never probes/acquires a gamepad; mount backend probes (Windows/Dokan/FUSE/case-sensitivity) now live behind `IPlatformCapabilities`/`SystemPlatformCapabilities` and `MountChdFiles`, `MountZipFiles`, `MountXisoFiles`, `MountXisoDrive`, `ZipArchiveInspector`, `XemuMountStrategy`, and `XisoMountStrategy` consume the injected capability contract; `IExternalLinkService`/`AvaloniaExternalLinkService` (with `SystemExternalLinkService` fallback) now owns validated URL/folder launching for emulator MAME/Geolith/download-link, manual-update/updater, folder-lock, and mount/Dokan dialog workflows; `IApplicationRecoveryService`/`AvaloniaApplicationRecoveryService` routes recovery prompts to updater reinstall/quit actions; both adapters are registered in DI; full adapter extraction remains.)*
- [ ] Prefer capability checks (`IPlatformCapabilities` or feature interfaces) over `#if WINDOWS` in business services. *(Progress: added `IPlatformCapabilities` with `IsWindows`/`IsLinux`/`IsMacOs`, `SupportsDokanMounts`, `SupportsFuseMounts`, and `IsFileSystemCaseInsensitive`; migrated the CHD/ZIP/XISO mount services, XISO/Xemu strategies, and ZIP archive path inspection to injected capabilities; `ArchitectureGuardTests.MountServicesUsePlatformCapabilitiesInsteadOfDirectOsProbes` prevents direct OS/Dokan/FUSE probes from returning to those files.)*
- [ ] Confine `#if WINDOWS` to platform adapter implementation files where possible.
- [ ] Review Core's Windows-oriented dependencies (`SharpDX`, `ProtectedData`, Windows-only audio packages) and isolate them in platform-specific projects or conditional adapter assemblies if the split remains worthwhile.
- [ ] Keep cross-platform tests able to run against fake/in-memory platform adapters. *(Progress: `SystemPlatformCapabilitiesTests` supplies fake capabilities to exercise Unix/unsupported mount and strategy branches on Windows, including backend availability and error-dialog ownership.)*

## 10. Add architecture fitness tests and documentation guards

- [x] Add tests/guards that Core does not reference UI projects/frameworks or import UI namespaces, and that Diagnostics has no project references (`ArchitectureGuardTests`).
- [ ] Add tests/guards that production services do not use static `Log.Logger` directly. *(Progress: `ArchitectureGuardTests.CoreSourcesDoNotUseStaticSerilogLogger` guards all Core sources; `AvaloniaSourcesDoNotUseStaticSerilogLoggerOutsideCompositionAndStaticUiHelpers` guards the Avalonia app outside the approved composition-root and static XAML-helper allowlist.)*
- [x] Add tests/guards limiting `#if WINDOWS` in Core to approved platform adapter files (`ArchitectureGuardTests`; extended with `AvaloniaWindowsConditionalCompilationIsConfinedToPlatformAdaptersAndComposition` for the Avalonia app).
- [x] Use injectable `TimeProvider` in `LaunchSession` for play-time measurement (`LaunchSessionTests` uses a test clock).
- [ ] Add tests/guards for use of injectable time/clock abstractions in remaining timing-sensitive domain seams instead of `DateTime.Now`/`UtcNow`/`Task.Delay`. *(Progress: `TimeProvider.System` is registered in DI; `LauncherService` injects an optional `TimeProvider` for launch sessions/play-time measurement, and `PlayHistoryManager` accepts one on load/uses it for record timestamps and legacy fallback conversion (`PlayHistoryClockTests`). `ArchitectureGuardTests.LauncherAndPlayHistoryUseInjectedClockInsteadOfDateTimeNow` keeps direct clock calls out of launcher/play-history files; other timing seams still migrate incrementally.)*
- [ ] Add contract tests for launch strategies, persistence migrations, file formats, and store/Frontend import readers.
- [ ] Keep headless Avalonia smoke tests and extend them around dialogs, loading overlays, and shutdown paths.
- [x] Update architecture docs for the new build metadata, Avalonia composition root, `AsyncResourceScope`, and architecture guards.
- [ ] Keep architecture docs updated whenever project boundaries, DI ownership, or persistence formats change so documentation does not drift behind the code.

## Suggested delivery order

### Phase 1 — Low-risk housekeeping and clarity

- [x] Introduce `Directory.Packages.props` and `Directory.Build.props`.
- [ ] Centralize version metadata. *(Deferred pending packaging-script/test migration; see section 1.)*
- [x] Archive/remove the frozen WPF reference from the active tree (`wpf-reference-archive` tag; shared assets moved to `SharedAssets/`).
- [x] Update architecture and project docs to match the Avalonia-first reality.
- [ ] Make `internal` the default for Core types not needed externally. *(Progress: Core service helpers/implementations not referenced by any production project are now `internal`; `DatabaseFileState` became a top-level public contract enum so the SQLite implementation can stay internal; serialized/public-contract models remain public.)*

### Phase 2 — Composition and structure

- [x] Extract composition-root helpers from `App.axaml.cs`: `AvaloniaServiceRegistration`, `AppLogging`, `StartupArguments`, `StartupOrchestrator`, and `ShutdownCoordinator`.
- [x] Extract `AvaloniaServiceRegistration` from `App.axaml.cs`.
- [x] Remove new uses of `App.ServiceProvider` and inject dependencies through constructors (majority migrated; remaining uses are UI window/converters boundaries and three comments).
- [x] Introduce the keyed localization/dialog service and replace the per-message `IMessageBoxLibraryService` contract. *(Added `IUserDialogService`/`UserDialogRequest`/`UserDialogText` plus the launch-error, download/extraction, configuration-injection, emulator-error, update, recovery, and mount/Dokan dialog coordinators, `IExternalLinkService`, and `IApplicationRecoveryService`, removed all 311 per-message helpers, retired `IMessageBoxLibraryService` in favor of `IUserDialogService` across all call sites, and wired the adapters into DI; `MessageBoxLibraryService` is a ~128-line UI adapter.)*
- [ ] Split the largest services and views along the responsibilities listed above.

### Phase 3 — Reliability core

- [x] Implement `AsyncResourceScope` and adopt it in the main `LauncherService` cleanup.
- [x] Introduce `LaunchSession` on top of `AsyncResourceScope` (with injectable `TimeProvider`) and adopt it in `LauncherService`; remaining strategies/mount services can be migrated incrementally.
- [x] Introduce `OperationResult` and boundary-based logging/classification in stats/ApplicationStats; remaining flows can adopt it incrementally.
- [x] Add tracked background work (`BackgroundTaskTracker`) with shutdown cancellation/drain; retain existing generation scopes and expand cancellation coverage incrementally.
- [x] Consolidate persistence and migrations behind `IAppDataStore`. *(Unified-database callers including `AvaloniaLegacyMigrator` go through the store; legacy file parsing remains inside the migrator.)*
- [ ] Add race/failure/crash-recovery tests around launch, mounts, and storage. *(Progress: polling outcomes/cancellation and launch cleanup failure tests added; mount timeout/exit and crash-recovery cases remain.)*

### Phase 4 — Platform and long-term guards

- [ ] Extract platform adapters and remove scattered `#if WINDOWS` from business logic.
- [ ] Add architecture fitness tests.
- [ ] Review remaining oversized files and duplicated logic against the new boundaries.
- [ ] Keep dependency upgrades centralized and CI warning-clean with `jb inspectcode`.

## Explicit non-goals / cautions

- [ ] Do not attempt a full rewrite of the application into a new architecture.
- [ ] Do not add abstractions for every framework API; introduce seams where testing, platform variance, resource lifetime, or reliability actually requires them.
- [ ] Do not split Core into many micro-projects unless package/target/platform boundaries justify the overhead.
- [ ] Do not loosen existing regression, accessibility, localization, version, or bug-report classification guards during refactoring.
- [ ] Refactor incrementally behind passing builds and tests; keep each change reviewable.
