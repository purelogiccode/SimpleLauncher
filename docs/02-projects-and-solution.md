# 02 — Projects & Solution

> The main `SimpleLauncher.sln`, the WPF reference solution and the two documented projects in depth.
> Related: [01 — Overview](01-overview.md) · [04 — Architecture](04-architecture.md)

## Solution layout

The repository ships **two solutions**. `SimpleLauncher.sln` is the Avalonia-first main solution;
`SimpleLauncher.Wpf.Reference.sln` keeps the WPF implementation and its tests buildable for
reference/parity work. The WPF solution is **not** built by CI, published or bundled.

### Main solution - `SimpleLauncher.sln` (11 projects)

| Project | Kind | Role |
|---|---|---|
| `SimpleLauncher.Core` | Class library | **Shared logic** - services, models, interfaces, persistence, emulator config injection |
| `SimpleLauncher.Diagnostics` | Class library | Shared Serilog bug-report sink, app-data/log-path resolution and OS details (app, updater, tools) |
| `SimpleLauncher.Avalonia.Tests` | xUnit test project | 879 tests (`net11.0`, runs on Windows + Linux/WSL2 + macOS via `Avalonia.Headless`); **main fast suite**, including the shared version/localization guards |
| `SimpleLauncher.Avalonia.SlowTests` | xUnit test project | Main slow suite: cross-platform mount extraction fallback and platform guards |
| `SimpleLauncher.Avalonia.Updater` | Avalonia app (WinExe) | The single updater (`Updater.exe`) - downloads the release zip, extracts over the app folder, relaunches the app that launched it and migrates legacy WPF installs to the Avalonia `SimpleLauncher.exe` |
| `SimpleLauncher.Avalonia` | Avalonia UI app | **The shipped launcher** (Windows + Linux + macOS, x64/ARM64), published on Windows as `SimpleLauncher.exe`. Windows-only features (Dokan mounting, emulator config injection, F8 hotkey) are hidden/no-ops elsewhere; storefront scanning is available on Windows, Linux and macOS; Linux gets FUSE 3 mounting plus native launch paths (temp extraction, CHDSharp conversion, DOSBox `imgmount`); macOS ships an unsigned Apple Silicon DMG with extraction/conversion fallbacks (no FUSE, no bundled helpers, no in-app updater) |
| `SimpleLauncher.ResourceTranslator` | Tool | Translates missing keys in the shared packs (`SimpleLauncher.Core\Localization\strings.*.json`) via the OpenRouter API (default `z-ai/glm-5.3-flash`); see its [README](../SimpleLauncher.ResourceTranslator/README.md) |
| `Tools\Mame.DatCreator` | WPF tool | Builds `mame.dat` (MessagePack) from MAME `-listxml` + software lists |
| `Tools\RetroAchievements.DataFetcher` | CLI tool | Fetches the RA game database into `RetroAchievements.dat` |
| `Tools\XmlToBinaryConverter` | WPF tool | Converts `history.xml` ↔ `history.dat` (MessagePack) |

### WPF reference solution - `SimpleLauncher.Wpf.Reference.sln` (6 projects)

`SimpleLauncher` (WPF app), `SimpleLauncher.Tests` (~182 test files, fast reference suite),
`SimpleLauncher.SlowTests` (app-launch/mount/live-endpoint reference suite),
`SimpleLauncher.Core`, `SimpleLauncher.ResourceTranslator` and `Tools\XmlToBinaryConverter`.
The WPF reference is frozen: it is intentionally outside CI and is not updated to mirror
Avalonia/Core changes. Shared-Core test coverage from this suite is being ported into
`SimpleLauncher.Avalonia.Tests`; the WPF-only UI tests stay with the reference app.

Dependency edges: `SimpleLauncher -> SimpleLauncher.Core`; `SimpleLauncher.Tests -> SimpleLauncher`;
`SimpleLauncher.Avalonia.Tests -> SimpleLauncher.Avalonia`; `SimpleLauncher.Avalonia.Updater`
references `SimpleLauncher.Diagnostics`; `SimpleLauncher.Avalonia` references Core + Diagnostics;
`SimpleLauncher.Core -> SimpleLauncher.Diagnostics`; `SimpleLauncher.Diagnostics` has no project
references.

## `SimpleLauncher\SimpleLauncher.csproj` (WPF reference app)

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

- **Versioning:** `5.9.3`; the WPF reference is frozen and no longer the version source. `SimpleLauncher.Avalonia/SimpleLauncher.Avalonia.csproj` is canonical; Core, the Avalonia manifest and the updater are synchronized by `VersionConsistencyTests` (Avalonia fast suite); packaging scripts read the Avalonia csproj too.
- **`InternalsVisibleTo("SimpleLauncher.Tests")`** — tests reach internal members.
- **Copy-to-output payloads** (`<None Update=... CopyToOutputDirectory>`):
  - `appsettings.json` (Always), `WhatsNew.md` (PreserveNewest), `mame.dat` (Always), system images `images\systems\*.png` (Always), `audio\*.mp3`.
  - `tools\*` runtime helpers: `CHDMounter\`, `RetroAchievementsSharp\`, `SimpleXisoDrive\`, `SimpleZipDrive\` (one subfolder per OS/architecture) and the `SevenZip\` fallback binaries - see [11 — Bundled Tools](11-bundled-tools.md).
- **Global usings:** `System.IO`, `System.Net.Http`, `Serilog`.
- **`NoWarn`: NU1903;CS0436**.
- Startup object is `SimpleLauncher.App` (see [04 — Architecture](04-architecture.md#startup-sequence)).

### App packages (selected)

| Package | Version | Used for |
|---|---|---|
| MahApps.Metro | 2.4.11 | UI theme/controls |
| CommunityToolkit.Mvvm | 8.4.2 | ViewModels (ObservableObject, RelayCommand) |
| MessagePack | 3.1.12 | Binary data files |
| Microsoft.Extensions.* | 11.0.0 | Configuration, DI, HTTP, resilience |
| Microsoft.Extensions.Http.Resilience | 11.0.1 | Polly retry policy on downloads |
| Microsoft.Data.Sqlite / SourceGear.sqlite3 | 11.0.0 / 3.53.4 | SQLite (unified `settings.dat`, Amazon scan, Stella settings) |
| SharpCompress | 0.50.12 | Archive extraction |
| NAudio (Core / Wasapi / WinMM / SoundFile / Alsa) | 3.3.0 | UI sound effects (Windows + Linux; macOS uses the system `afplay` CoreAudio command) |
| NLayer + NLayer.NAudioSupport | 3.0.0 | Managed MP3 decoding on Linux (`net11.0` TFM only; no libsndfile needed) |
| SharpDX + XInput + DirectInput | 4.2.0 | Gamepad input (Windows) |
| InputSimulatorCore | 1.0.5 | Mouse simulation from gamepad (Windows) |
| Hexa.NET.SDL2 | 1.2.17 | Gamepad input on Linux/macOS (`net11.0` TFM only; bundles the native SDL2 binaries) |
| Serilog (+ Sinks.Async/Debug/File) | 4.4.1 | Logging |
| Tomlyn | 2.11.1 | TOML parsing (Xenia, Yumir configs) |
| YamlDotNet | 18.1.0 | YAML parsing (RPCS3 config) |
| PBPSharp | 1.1.8 | PBP disc extraction (NuGet package replacing the old vendored copy) |
| Meziantou.Analyzer | 3.0.343 | Static analysis (PrivateAssets) |
| Microsoft.CodeAnalysis.NetAnalyzers | 11.0.100 | Static analysis |

## `SimpleLauncher.Core\SimpleLauncher.Core.csproj` (the library)

Key properties: `net11.0-windows`, `IsPackable=true`, `Nullable` enabled, `LangVersion 15`, `DebugType=embedded`, version `5.9.3`.

- **`InternalsVisibleTo`:** `SimpleLauncher.Tests`, `SimpleLauncher`, `SimpleLauncher.New`, `SimpleLauncher.Avalonia`, `SimpleLauncher.Avalonia.Tests`, `SimpleLauncher.New.Tests`.
- **Global usings:** `System.IO`, `System.Net.Http`, `Serilog` — so every Core service takes a Serilog `ILogger` by convention.
- Packages: the same core set as the app (CommunityToolkit.Mvvm, MessagePack, Microsoft.Extensions.*, SharpCompress, NAudio, SharpDX*, Serilog, Tomlyn, YamlDotNet, SourceGear.sqlite3, Meziantou.Analyzer) — no WPF/MahApps (it targets `net11.0-windows` because of DPAPI `ProtectedData`, `System.Drawing`-adjacent helpers, and Windows-specific services, but stays UI-agnostic). RetroAchievements hashing is **not** a package: all hash computation is delegated to the bundled `tools\RetroAchievementsSharp\` CLI binaries (see [09 — RetroAchievements](09-retroachievements.md#hashing)).
- **Shared localization packs:** `Localization\strings.{lang}.json` (18 languages, canonical `strings.en.json`) are the single source for the shipped Avalonia app and the WPF reference — both embed them in their assemblies (WPF pack resources, Avalonia manifest resources; see [15 — Development](15-development.md#localization)).

## `SimpleLauncher.Avalonia\SimpleLauncher.Avalonia.csproj` (the shipped app)

Key properties: `net11.0` + `net11.0-windows` (dual target - the `net11.0` TFM is Linux/macOS-only and rejects Windows RIDs via a build guard), `Avalonia 12.2.0`, `UseWindowsForms=False`, canonical version source (5.9.3, synced to Core/the updater), `StartupObject = SimpleLauncher.Avalonia.Program`. The Windows release publishes this project as `SimpleLauncher.exe`.

- **Reuses `SimpleLauncher.Core`** for all business logic (launch, scanning, persistence, emulator config injection, RA).
- **Windows-only services** (`#if WINDOWS`, `net11.0-windows`): F8 global hotkey (`AvaloniaGlobalHotkeyService`), active-window screenshot (`AvaloniaActiveWindowScreenshotService` + `WindowScreenshot` Win32 helpers, `System.Drawing.Common` package conditional on the windows TFM).
- **Cross-platform services**: `AvaloniaTrayIconManager` (Avalonia `TrayIcon` + `NativeMenu`; `icon\icon.ico` copied to output), `AvaloniaFilePickerService` (platform-aware filters, dialogs parented to the active window), `EmulatorConfigHandlerRegistration` (the 21 pre-launch config handlers are registered on Windows only), `AvaloniaDispatcherService`, embedded JSON localization (manifest resources `SimpleLauncher.Avalonia.Resources.strings.*.json` sourced from `SimpleLauncher.Core\Localization`, 18 languages, 2671 keys each, all files in full key parity with `strings.en.json`).
- Remaining work is tracked in [`References/TODO.md`](../References/TODO.md). All 44 windows and 21 `Inject*` dialogs are headless-smoke-tested via `AvaloniaViewSmokeTests` (45 window + 21 inject tests); `RetroAchievementsViewModel` and `RetroAchievementsSettingsViewModel` have full unit coverage in both WPF and Avalonia (30 + 19 tests). The Linux regression suite pins every finding of the Linux review (LB-01 … LB-23) — see [14 — Testing](14-testing.md).

## Folder structure of the app project

```
SimpleLauncher/
├── App.xaml(.cs)            DI composition root, startup sequence
├── MainWindow.xaml(.cs)     + 12 partials (hosts, menus, pagination, search, close events…)
├── *.xaml(.cs)              23 root windows (About, Debug, EasyMode, FirstRunWizard, EditSystem, InjectConfig…)
├── InjectConfigWindows/     21 emulator config-injection dialogs
├── Pages/                   Favorites, GlobalSearch, PlayHistory
├── ViewModels/              45 ViewModels (incl. 21 Inject*ConfigViewModel)
├── Services/                UI services, launch handlers, scanners, RA, favorites, play history…
├── Interfaces/              host & service interfaces (29)
├── Models/                  app-side models (SearchResult, WindowScreenshot, RaAchievement…)
├── resources2/              theme overrides (HighContrast, Midnight)
├── tools/                   bundled executables (see 11)
├── samples/                 emulator config templates (samples\{Emulator}\*)
├── audio/ images/ icon/     shipped assets
└── appsettings.json, app.manifest, mame.dat, parameters.md, WhatsNew.md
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
