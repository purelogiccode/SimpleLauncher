# 14 — Testing

> The test projects, conventions, coverage, and how to run the tests.
> Related: [manual-tests.md](manual-tests.md) (manual checklist) · [02 — Projects & Solution](02-projects-and-solution.md)

## Projects

- `SimpleLauncher.Avalonia.Tests` - xUnit (`net11.0`, runs on Windows, Linux/WSL2 **and macOS**), references `SimpleLauncher.Avalonia`; uses `Avalonia.Headless 12.2.2` for window construction tests. **Main fast suite** (in `SimpleLauncher.sln`), including the shared version/appsettings/localization guards.
- `SimpleLauncher.Avalonia.SlowTests` - xUnit (`net11.0`), **main slow suite**: cross-platform mount extraction fallback and platform guards.
- Frameworks: **xUnit 2.9.3**, **Moq 4.21.0**, **Avalonia.Headless 12.2.2**, Serilog `ILogger` mocks; Meziantou analyzer enabled.
- **~295 Avalonia test files / 3,377 fast tests** plus **11 slow tests** (5.9.8 count). The WPF reference test projects (`SimpleLauncher.Tests` / `SimpleLauncher.SlowTests`) were removed; their shared-Core coverage was ported to the Avalonia suite (path/security helpers, settings, cover matching, emulator config injection, mount/file finders, launch strategies, sanitizers, models, cleanup, favorites/play history, system persistence, stats failure handling, bug-report formatting, Easy Mode fallback and RetroAchievements). The frozen WPF application is archived at tag `wpf-reference-archive`. Avalonia tests run on a dedicated headless UI thread (`TestEnvironment.cs:HeadlessAvalonia`).
- **Store scanning and startup coverage (5.9.2)** — `GameStoreScannerTests` pins the Windows scanner rules (Steam `FullyInstalled`, Epic manifests/DLC filters, GOG play tasks, Battle.net product IDs, registry views), the Unix parsers (Steam `shortcuts.vdf`, Heroic/Lutris databases, itch `butler.db`, CrossOver `cxmenu.conf`/`.lnk`, `.desktop` `Exec` quoting), shortcut writing (`.url`/`.sh`, quoting, executable bit) and platform guards; the startup tests cover deferred all-system counts/watchers, the `system-card` style and the icon delay.
- **Linux regression coverage (LB-01 … LB-23)** — the cross-platform suite pins each fixed finding: ZIP/RPCS3/ScummVM temp extraction (`MountZipFilesCrossPlatformTests`), DOSBox CHD/ISO `imgmount` (`DosBoxChdLinuxTests`, `DosBoxIsoLinuxTests`, `Iso9660ImageReaderTests`), emulator pickers (`ExecutableFileFilterTests`) and `CheckPath` on Unix, case-insensitive extraction (`ExtractionServiceTests`, `DosBoxCaseSensitivityTests`), RA emulator-integration gating (`EmulatorConfigHandlerRegistrationTests`), audio decoders/degradation (`PlaySoundEffectsTests`), mount platform guards (`MountPlatformGuardTests`), archive entry normalization + Unix execute bits (`ExtractionServiceTests`), updater case-variant Zip-Slip and missing-asset Information logging (`AvaloniaCheckForUpdatesServiceTests`), invalid-executable errno + separator normalization (`PathHandlingCrossPlatformTests`), multi-track CHD cleanup (`ChdMountStrategyCleanupTests`).
- **Post-5.9.7 deep-review coverage** - regression tests pin the startup UI-thread contract (`ArchitectureGuardTests.StartupOrchestratorKeepsUiAffineStartupTasksOnTheUiThread`), recovery prompts dismissing with Cancel/Escape vs no-owner (`RecoveryDialogCoordinatorTests`), the Azahar missing-directory probe (`EmulatorConfigInjectionTests2`), unsafe cover-catalog slugs (`CoverCatalogDownloadServiceTests`), wrapped environment failure and SQLite error-code classification (`UnifiedSettingsNativeLibraryTests`), credential-protection save aborts and failed-database-load save suppression (`SettingsManagerSaveFailureTests`, `FavoritesPlayHistoryDatabaseTests`), partial settings imports (`UnifiedSettingsDatabaseTests`), expected API/status/update-metadata logging (`RetroAchievementsServiceNetworkFailureTests`, `StatsApiReportingTests`, `AvaloniaCheckForUpdatesServiceTests`), fingerprint-aware RetroAchievements hash freshness (`RetroAchievementsHashScannerTests`), RA no-credentials overlay clearing (`RetroAchievementsWindowNoCredentialsTests`), ZIP traversal/ScummVM history forwarding, ISO/CHD/ZIP/XISO cancellation and cleanup, overlay-less RA filter operations (`ViewLoadCoordinatorTests`), navigation clearing stale Favorites/RetroAchievements/search state (`MainViewModelQuickActionsTests`), and dialog/operation-gate behavior. Database-path/native-library/settings-file test overrides are `AsyncLocal` and the legacy migrator uses a per-database-path gate, so parallel test classes stay isolated (`DatabaseOverrideIsolationTests`). macOS path-case behavior shares the platform-capability/path helper rules across archive extraction, scan traversal, migration serialization, storefront deduplication and updater containment.
- **Manual Linux smoke test** - the packaged `linux-x64` bundle (framework-dependent single-file, from `scripts/package-release-linux.ps1`) was run by hand on **Debian 13 (trixie) x64** (GNOME Wayland/Xwayland): first-run "Welcome" dialog and main window render with no errors (2026-09-24) — see [manual-tests.md](manual-tests.md).

## Test helpers

### `SimpleLauncher.Avalonia.Tests\TestEnvironment.cs` / `TestDependencies.cs`

| Helper | Purpose |
|---|---|
| `HeadlessAvalonia` | Initializes the Avalonia headless platform on a dedicated UI thread pumping `Dispatcher.UIThread`; `RunOnUiThread` / `WaitUntilAsync` helpers |
| `TestEnvironment` | Portable `settings.xml` in test output (never writes to `%LOCALAPPDATA%`); `ConfigurationFromJson` helper |
| `TestDependencies` | Builders for `SettingsManagerService`, `PlaySoundEffects`, `IResourceProvider` (returns fallback), `IHttpClientFactory` fake, `ILogger`/`IMessageBox` mocks, identity credential protector |
| `UnifiedTestDatabase` | Redirects the unified SQLite database to an isolated temp file (AsyncLocal flow-scoped override) and seeds systems/favorites/history |
| `BugReportIsolation` | Module initializer that disables live bug-report submissions for the whole test process |

## What is covered (summary)

**Avalonia (`SimpleLauncher.Avalonia.Tests`):** settings & system manager persistence, favorites, play history, game scanner core, file finder, search orchestrator, cover-folder index and fuzzy matching, launch strategies (default, DOSBox, Commander Genius, CHD/CUE, PBP, XISO, Xemu image.iso, ZIP), mount-strategy matching, Core emulator config-injection services, models/DTOs, path/URL/sanitizer/pagination/filter helpers, RetroAchievements manager/matcher/hasher, Steam VDF parser, update-check logic, API connectivity, converters; shared localization packs (`SimpleLauncher.Core\Localization`, used-key scan/auto-add for `GetString`/`TryFindResource`, duplicate keys, alphabetical order, embedded-payload loading/packaging); parameter resolver API service, `system.xml` writer + emulator XML helpers, game file watcher, loading overlay, UI reset, status bar, menu check-marks, credential protector, system-selection ViewModel, default-folder/temp/missing-file services.

Avalonia-specific services: `AvaloniaPaginationService`, `AvaloniaGameCacheService` + orchestrator, `AvaloniaLanguageMenuService` + `GameFileWatcherService`, `AvaloniaHelpUserService`, `AvaloniaCheckForUpdatesService` (GitHub + secondary server, zip-slip, updater launch), `AvaloniaTrayIconManager` (headless), converters (`BoolToVisibility`, `InverseBool`, `NullToVisibility`, `SmartTitleCase`, `BooleanToFavoriteStatus`, `ConsoleToCardHeight`, `PathToImage` with headless Bitmap), `SystemImageResolver`, `SteamVdfParser`, `PlaySoundEffects` (managed MP3/WAV decoder dispatch, expected-failure classification, corrupt-file Information logging, graceful no-device playback), 15 ViewModels (`About`, `Support`, `Debug`, `GlobalStats`, `SoundConfiguration`, `Set*`, `RomHistory`, `DownloadImagePack`, `WindowSelectionDialog`, `FlashOverlay`, `UpdateHistory`, `UpdateLog`, `FavoritesSection`, `EasyMode`, `Sidebar`, `InjectDolphin` + `InjectAres*` etc.), launch strategies (`ChdMount`, `PbpToCue`, `CommanderGenius`, `ChdToCue`, `DosBox`, `XemuMount` with priority ordering), `StorefrontGameScanner`, `EmulatorPathResolver`, `AppDataPaths`, `DeleteSystem` integration (atomic `system.xml` write via temp file + `SystemManager` reload), `RetroAchievementsViewModelTests` (30 tests, `FetchUnlocks` date validation, `ResetDates`, `GetProfileUrl` encoding, `Ctor` defaults) and `RetroAchievementsSettingsViewModelTests` (19 tests, async `RequestExePath`, token fetch/save, configurator dispatch for 7 emulators, success/failure/throws), `AvaloniaViewSmokeTests` (45 tests, headless construction of every Window: `About`, `Support`, `Debug`, `GlobalStats`, `UpdateHistory`/`UpdateLog`, `WindowSelectionDialog`, `FlashOverlay`, `DosBoxFileSelection`, `DownloadImagePack`, `ImageViewer`, `Preferences`, `EasyMode`, `SystemSelection`, `RetroAchievements*` (3), `Inject*` 21 windows, `SoundConfiguration`, `Set*`; verifies `!XamlIlPopulate` without a display and guards against `Cursor="SizeWE"` regressions), `DeleteSystemIntegrationTests` (4 tests, atomic delete + `InvalidateCache` + multi-delete), and the resource-coverage suite: `DetectMissingResourceStringsTests` (scans `.cs` `GetString(...)`/`.axaml` `{ext:Translate Key}` usage, auto-adds missing keys + fallbacks to `strings.en.json`, and verifies every language file has the full English key set), `DetectMismatchedResourceStringsTests` (same key, different C# fallback literals across languages) and `LocalizationTests` (key parity with per-language missing-key report + translator hint, empty-value detection, AXAML `TranslateExtension` usage).

**What remains not covered (manual/live):** live file mounting (Dokan `SimpleZipDrive`/`SimpleXisoDrive`/`CHDMounter`), store scanners against real registry installs, gamepad/DirectInput, NAudio device playback, RA live API against real accounts, per-emulator launch with real executables — see **[manual-tests.md](manual-tests.md)** for the full manual checklist.

## Running the tests

```bash
# Main solution - Avalonia fast suite (headless, Windows/Linux/WSL2/macOS, ~30 s)
dotnet test SimpleLauncher.Avalonia.Tests/SimpleLauncher.Avalonia.Tests.csproj

# Avalonia - single class
dotnet test SimpleLauncher.Avalonia.Tests/SimpleLauncher.Avalonia.Tests.csproj \
  --filter "FullyQualifiedName~RetroAchievementsViewModelTests"

# Slow suite (only before a deploy or when explicitly asked, ~1 s)
dotnet test SimpleLauncher.Avalonia.SlowTests/SimpleLauncher.Avalonia.SlowTests.csproj
```

> ? **Fast/slow split (no filtering):** the suites are split **by project**, never by `[Trait]`/filter. The main fast suite is `SimpleLauncher.Avalonia.Tests`; the slow suite is `SimpleLauncher.Avalonia.SlowTests`. Slow tests run **only before a deploy or when the admin asks**. Every test in a project always runs unfiltered with `dotnet test` - never add a filter, quarantine or runtime skip. Slow tests self-skip cleanly when their media/tools are absent (mount integration needs the Dokan driver and the bundled mount tools).

## Writing new tests — conventions

- One test file per production class: `XxxTests.cs`; test class name matches the target.
- `using Xunit;` is optional because the test project has `<Using Include="Xunit" />` globally.
- Mock interfaces with Moq; use real temp directories for filesystem services (`Path.GetTempPath()` + GUID, cleanup in `Dispose`).
- **Avalonia**-touching tests use `HeadlessAvalonia.RunOnUiThread` / `HeadlessAvalonia.EnsureInitialized` + `TestDependencies` builders (see `ConverterTests`, `AvaloniaViewSmokeTests`, `RetroAchievementsViewModelTests`). Bitmap/TrayIcon/Dispatcher require the headless platform.
- Unified database path, native-library availability and settings-file path test overrides are `AsyncLocal`, so tests using them run in parallel safely; the legacy migrator's once-per-database-path guard isolates distinct temp databases. Tests that mutate genuinely process-global state (static `App.ServiceProvider`, local Easy Mode cache) join a `DisableParallelization = true` collection.
- Timing-based tests (watcher debounce) keep delays small and use `TaskCompletionSource` + `WaitAsync` timeouts.
- String assertions use `StringComparer.Ordinal` overloads (Meziantou MA0002/MA0074).
- For HTTP-dependent services (`AvaloniaCheckForUpdatesService`, `RetroAchievementsService`), inject a fake `HttpMessageHandler` via `TestDependencies.HttpClientWith` / `TestDependencies.HttpFactory` — never hit live endpoints.

## Related docs

- [manual-tests.md](manual-tests.md)
- [15 — Development](15-development.md)
- [13 — Logging & Debug](13-logging-and-debug.md)
