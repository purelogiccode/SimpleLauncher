# 02 — Projects & Solution

> The main `SimpleLauncher.sln`, the archived WPF reference and the active projects in depth.
> Related: [01 — Overview](01-overview.md) · [04 — Architecture](04-architecture.md)

## Solution layout

The repository ships `SimpleLauncher.sln` as the Avalonia-first active solution. The frozen WPF
reference (`SimpleLauncher` app + `SimpleLauncher.Wpf.Reference.sln`) has been removed from
`master` and archived at tag `wpf-reference-archive`; it is not in the source tree, built by CI,
published or bundled. Shared runtime assets that formerly lived under `SimpleLauncher/` now live
under `SharedAssets/` (`tools/`, `samples/`, `audio/`, data files and Easy Mode catalogs).

### Main solution - `SimpleLauncher.sln` (11 projects)

| Project | Kind | Role |
|---|---|---|
| `SimpleLauncher.Core` | Class library | **Shared logic** - services, models, interfaces, persistence, emulator config injection |
| `SimpleLauncher.Diagnostics` | Class library | Shared Serilog bug-report sink, app-data/log-path resolution and OS details (app, updater, tools) |
| `SimpleLauncher.Avalonia.Tests` | xUnit test project | 3,358 tests (`net11.0`, runs on Windows + Linux/WSL2 + macOS via `Avalonia.Headless`); **main fast suite**, including the shared version/localization guards |
| `SimpleLauncher.Avalonia.SlowTests` | xUnit test project | Main slow suite: cross-platform mount extraction fallback and platform guards |
| `SimpleLauncher.Avalonia.Updater` | Avalonia app (WinExe) | The single updater (`Updater.exe`) - downloads the release zip, extracts over the app folder, relaunches the app that launched it and migrates legacy WPF installs to the Avalonia `SimpleLauncher.exe` |
| `SimpleLauncher.Avalonia` | Avalonia UI app | **The shipped launcher** (Windows + Linux + macOS, x64/ARM64), published on Windows as `SimpleLauncher.exe`. Windows-only features (Dokan mounting, emulator config injection, F8 hotkey) are hidden/no-ops elsewhere; storefront scanning is available on Windows, Linux and macOS; Linux gets FUSE 3 mounting plus native launch paths (temp extraction, CHDSharp conversion, DOSBox `imgmount`); macOS ships an unsigned Apple Silicon DMG with extraction/conversion fallbacks (no FUSE, no bundled helpers, no in-app updater) |
| `SimpleLauncher.ResourceTranslator` | Tool | Translates missing keys in the shared packs (`SimpleLauncher.Core\Localization\strings.*.json`) via the OpenRouter API (default `z-ai/glm-5.3-flash`); see its [README](../SimpleLauncher.ResourceTranslator/README.md) |
| `Tools\Mame.DatCreator` | WPF tool | Builds `mame.dat` (MessagePack) from MAME `-listxml` + software lists |
| `Tools\RetroAchievements.DataFetcher` | CLI tool | Fetches the RA game database into `RetroAchievements.dat` |
| `Tools\XmlToBinaryConverter` | WPF tool | Converts `history.xml` ↔ `history.dat` (MessagePack) |

### Archived WPF reference - tag `wpf-reference-archive` (historical)

The frozen WPF app, `SimpleLauncher.Wpf.Reference.sln` and its tests are preserved at tag
`wpf-reference-archive` and are not part of `master`. Shared-Core coverage was ported into
`SimpleLauncher.Avalonia.Tests`.

Dependency edges in the active tree: `SimpleLauncher.Avalonia.Tests -> SimpleLauncher.Avalonia`;
`SimpleLauncher.Avalonia.Updater` references `SimpleLauncher.Diagnostics`;
`SimpleLauncher.Avalonia` references Core + Diagnostics; `SimpleLauncher.Core ->
SimpleLauncher.Diagnostics`; `SimpleLauncher.Diagnostics` has no project references.

## Archived `SimpleLauncher\SimpleLauncher.csproj` (historical details)

Key properties:

```xml
<TargetFramework>net11.0-windows</TargetFramework>
<OutputType>WinExe</OutputType>
<UseWPF>true</UseWPF>
<LangVersion>15</LangVersion>
<Nullable>enable</Nullable>
<RuntimeIdentifiers>win-x64;win-arm64</RuntimeIdentifiers>
<ApplicationManifest>app.manifest</ApplicationManifest>
<StartupObject>SimpleLauncher.App</StartupObject>
<AssemblyVersion>5.9.1</AssemblyVersion>
<FileVersion>5.9.1</FileVersion>
<Version>5.9.1</Version>
<AllowUnsafeBlocks>true</AllowUnsafeBlocks>
<RuntimeFrameworkVersion>11.0.0</RuntimeFrameworkVersion>
<SupportedOSPlatformVersion>7.0</SupportedOSPlatformVersion>
```

- **Versioning:** `5.9.7`; the archived WPF reference is no longer the version source. `SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj` is canonical; Core, the Avalonia manifest and the updater are synchronized by `VersionConsistencyTests` (Avalonia fast suite); packaging scripts read the Avalonia csproj too.
- **`InternalsVisibleTo`:** `SimpleLauncher`, `SimpleLauncher.Avalonia`, `SimpleLauncher.Avalonia.Tests`, `SimpleLauncher.Avalonia.SlowTests`.
- **Copy-to-output payloads** (`<None Update=... CopyToOutputDirectory>`):
  - `appsettings.json` (Always), `WhatsNew.md` (PreserveNewest), `mame.dat` (Always), system images `images\systems\*.png` (Always), `audio\*.mp3`.
  - `tools\*` runtime helpers: `CHDMounter\`, `RetroAchievementsSharp\`, `SimpleXisoDrive\`, `SimpleZipDrive\` (one subfolder per OS/architecture) and the `SevenZip\` fallback binaries - see [11 — Bundled Tools](11-bundled-tools.md).
- **Global usings:** `System.IO`, `System.Net.Http`, `Serilog`.
- **`NoWarn`: NU1903;CS0436**.
- Startup object is `SimpleLauncher.App` (see [04 — Architecture](04-architecture.md#startup-sequence)).

### App packages (selected)

| Package | Version | Used for |
|---|---|---|
| Avalonia (+ Desktop/Fluent/Headless/Themes) | 12.2.2 | Cross-platform UI (Windows, Linux, macOS); `Avalonia.Controls.DataGrid` 12.1.2, `Avalonia.Labs.Panels` 12.2.0 |
| CommunityToolkit.Mvvm | 8.4.2 | ViewModels (ObservableObject, RelayCommand) |
| MessagePack | 4.1.2 | Binary data files |
| Microsoft.Extensions.* | 11.0.1 | Configuration, DI, HTTP, caching |
| Microsoft.Extensions.Http.Resilience | 11.1.0 | Polly retry policy on downloads |
| Microsoft.Data.Sqlite / SourceGear.sqlite3 | 11.0.1 / 3.55.0 | SQLite (unified `settings.dat`, Amazon scan, Stella settings) |
| LiteDB | 5.0.21 | Playnite 10 library import (LiteDB upgrades a temporary copy of the v4 `games.db`/`platforms.db`) |
| SharpCompress | 1.0.0 | Archive extraction |
| NAudio (Core / Wasapi / WinMM / SoundFile / Alsa) | 3.4.0 (Wasapi 22.0.0) | UI sound effects (Windows + Linux; macOS uses the system `afplay` CoreAudio command) |
| NLayer + NLayer.NAudioSupport | 3.1.1 | Managed MP3 decoding on Linux (`net11.0` TFM only; no libsndfile needed) |
| SharpDX + XInput + DirectInput | 4.2.0 | Gamepad input (Windows) |
| InputSimulatorCore | 1.0.5 | Mouse simulation from gamepad (Windows) |
| Hexa.NET.SDL2 | 1.2.17 | Gamepad input on Linux/macOS (`net11.0` TFM only; bundles the native SDL2 binaries) |
| Serilog (+ Sinks.Async/Debug/File/Console) | 4.4.2 | Logging |
| Tomlyn | 2.11.6 | TOML parsing (Xenia, Yumir configs) |
| YamlDotNet | 18.1.2 | YAML parsing (RPCS3 config) |
| PBPSharp | 1.1.10 | PBP disc extraction (NuGet package replacing the old vendored copy) |
| Meziantou.Analyzer | 3.0.362 | Static analysis (PrivateAssets) |
| Microsoft.CodeAnalysis.NetAnalyzers | 11.0.101 | Static analysis |
| Roslynator.Analyzers | 5.1.0 | Static analysis (PrivateAssets) |

## `SimpleLauncher.Core\SimpleLauncher.Core.csproj` (the library)

Key properties: `net11.0;net11.0-windows` (dual target so Core stays usable from Linux/macOS tests and tools), `IsPackable=true`, `Nullable` enabled, `LangVersion 15`, `DebugType=embedded`, version `5.9.7`.

- **`InternalsVisibleTo`:** `SimpleLauncher`, `SimpleLauncher.Avalonia`, `SimpleLauncher.Avalonia.Tests`, `SimpleLauncher.Avalonia.SlowTests`.
- **Global usings:** `System.IO`, `System.Net.Http`, `Serilog` — so every Core service takes a Serilog `ILogger` by convention.
- Packages: the same core set as the app (CommunityToolkit.Mvvm, MessagePack, Microsoft.Extensions.*, SharpCompress, NAudio, SharpDX*, Serilog, Tomlyn, YamlDotNet, SourceGear.sqlite3, Meziantou.Analyzer) - no Avalonia/WPF UI packages (it targets both TFMs because of DPAPI `ProtectedData`, `System.Drawing`-adjacent helpers, and Windows-specific services, but stays UI-agnostic). RetroAchievements hashing is **not** a package: all hash computation is delegated to the bundled `tools\RetroAchievementsSharp\` CLI binaries (see [09 - RetroAchievements](09-retroachievements.md#hashing)).
- **Shared localization packs:** `Localization\strings.{lang}.json` (18 languages, canonical `strings.en.json`) are embedded by the shipped Avalonia app as manifest resources; the archived WPF reference embedded the same files as pack resources (see [15 - Development](15-development.md#localization)).

## `SimpleLauncher.Avalonia\SimpleLauncher.Avalonia.csproj` (the shipped app)

Key properties: `net11.0` + `net11.0-windows` (dual target - the `net11.0` TFM is Linux/macOS-only and rejects Windows RIDs via a build guard), `Avalonia 12.2.2`, `UseWindowsForms=False`, canonical version source (5.9.7, synced to Core/the updater), `StartupObject = SimpleLauncher.Avalonia.Program`. The Windows release publishes this project as `SimpleLauncher.exe`.

- **Reuses `SimpleLauncher.Core`** for all business logic (launch, scanning, persistence, emulator config injection, RA).
- **Windows-only services** (`#if WINDOWS`, `net11.0-windows`): F8 global hotkey (`AvaloniaGlobalHotkeyService`), active-window screenshot (`AvaloniaActiveWindowScreenshotService` + `WindowScreenshot` Win32 helpers), selected-window screenshot adapter (`AvaloniaSelectedWindowScreenshotService`), `System.Drawing.Common` package conditional on the windows TFM; portable targets register `Unsupported*` no-op adapters.
- **Cross-platform services**: `AvaloniaTrayIconManager` (Avalonia `TrayIcon` + `NativeMenu`; `icon\icon.ico` copied to output), `AvaloniaFilePickerService` (platform-aware filters, dialogs parented to the active window), `EmulatorConfigHandlerRegistration` (the 21 pre-launch config handlers are registered on Windows only), `AvaloniaDispatcherService`, embedded JSON localization (manifest resources `SimpleLauncher.Avalonia.Resources.strings.*.json` sourced from `SimpleLauncher.Core\Localization`, 18 languages, 2,701 keys each, all files in full key parity with `strings.en.json`).
- Remaining work is tracked in [`References/TODO.md`](../References/TODO.md). All root windows and 21 `Inject*` dialogs are headless-smoke-tested via `AvaloniaViewSmokeTests`; `RetroAchievementsViewModel` and `RetroAchievementsSettingsViewModel` have full unit coverage (30 + 19 tests). The Linux regression suite pins every finding of the Linux review (LB-01 … LB-23) — see [14 — Testing](14-testing.md).

## Folder structure of the app and shared assets

```
SimpleLauncher.Avalonia/
├── Program.cs, App.axaml(.cs)   startup, single-instance and shutdown orchestration
├── Composition/                 AvaloniaServiceRegistration (DI composition root)
├── MainWindow.axaml(.cs)        main window + host partials
├── *.axaml(.cs)                 root windows
├── Views/, ViewModels/          views and ViewModels
├── Services/                    UI services, launch handlers, scanners, RA, favorites, play history
├── Interfaces/, Models/         app-side contracts and models
├── images/, icon/, audio/       embedded app assets
└── appsettings.json, app.manifest
```

```
SharedAssets/
├── tools/                       bundled helper payloads (see 11)
├── samples/                     emulator config templates (samples\{Emulator}\*)
├── audio/                       notification/UI sound files
├── EasyMode/Samples/            Easy Mode catalogs
└── WhatsNew.md, parameters.md, mame.dat, history.dat, RetroAchievements.dat
```
## Folder structure of the Core project

```
SimpleLauncher.Core/
├── Services/                ~30 areas (see 07 — Core Services)
├── Models/                  data models (Ra*, History, emulator settings, converters…)
├── Interfaces/              service contracts
└── (no UI, no XAML)
```

## Related docs

- [01 — Overview](01-overview.md)
- [07 — Core Services](07-core-services.md)
- [11 — Bundled Tools](11-bundled-tools.md)
- [15 — Development](15-development.md)
