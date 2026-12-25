[![CI](https://github.com/purelogiccode/SimpleLauncher/actions/workflows/ci.yml/badge.svg?branch=master)](https://github.com/purelogiccode/SimpleLauncher/actions/workflows/ci.yml)
[![Package dry run](https://github.com/purelogiccode/SimpleLauncher/actions/workflows/package-dry-run.yml/badge.svg)](https://github.com/purelogiccode/SimpleLauncher/actions/workflows/package-dry-run.yml)
[![GitHub release](https://img.shields.io/github/v/release/purelogiccode/SimpleLauncher)](https://github.com/purelogiccode/SimpleLauncher/releases)
[![Released](https://img.shields.io/github/release-date/purelogiccode/SimpleLauncher?label=released)](https://github.com/purelogiccode/SimpleLauncher/releases)
[![Downloads (latest)](https://img.shields.io/github/downloads/purelogiccode/SimpleLauncher/latest/total?label=downloads%20%28latest%29)](https://github.com/purelogiccode/SimpleLauncher/releases/latest)
[![Total downloads](https://img.shields.io/github/downloads/purelogiccode/SimpleLauncher/total)](https://github.com/purelogiccode/SimpleLauncher/releases)
[![Stars](https://img.shields.io/github/stars/purelogiccode/SimpleLauncher?label=stars)](https://github.com/purelogiccode/SimpleLauncher/stargazers)
[![Forks](https://img.shields.io/github/forks/purelogiccode/SimpleLauncher?label=forks)](https://github.com/purelogiccode/SimpleLauncher/forks)
[![Contributors](https://img.shields.io/github/contributors/purelogiccode/SimpleLauncher?label=contributors)](https://github.com/purelogiccode/SimpleLauncher/graphs/contributors)
[![Open issues](https://img.shields.io/github/issues/purelogiccode/SimpleLauncher?label=issues)](https://github.com/purelogiccode/SimpleLauncher/issues)
[![Open pull requests](https://img.shields.io/github/issues-pr/purelogiccode/SimpleLauncher?label=pull%20requests)](https://github.com/purelogiccode/SimpleLauncher/pulls)
[![Last commit](https://img.shields.io/github/last-commit/purelogiccode/SimpleLauncher/master?label=last%20commit)](https://github.com/purelogiccode/SimpleLauncher/commits/master)
[![Commits per month](https://img.shields.io/github/commit-activity/m/purelogiccode/SimpleLauncher?label=commits%2Fmonth)](https://github.com/purelogiccode/SimpleLauncher/graphs/commit-activity)
[![PRs welcome](https://img.shields.io/badge/PRs-welcome-brightgreen.svg)](https://github.com/purelogiccode/SimpleLauncher/pulls)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux%20(x64%20%7C%20ARM64)%20%7C%20macOS%20(Apple%20Silicon)-blue)](https://github.com/purelogiccode/SimpleLauncher/releases)
[![.NET](https://img.shields.io/badge/.NET-11-512BD4)](https://dotnet.microsoft.com/download)
[![Language: C#](https://img.shields.io/badge/language-C%23-239120)](https://learn.microsoft.com/dotnet/csharp/)
[![UI: Avalonia](https://img.shields.io/badge/UI-Avalonia-8B44AC)](https://avaloniaui.net/)
[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE.txt)
[![Docs: GitHub Pages](https://img.shields.io/badge/docs-GitHub%20Pages-blue)](https://purelogiccode.github.io/SimpleLauncher/docs.html)
[![Docs deploy](https://github.com/purelogiccode/SimpleLauncher/actions/workflows/docs.yml/badge.svg)](https://github.com/purelogiccode/SimpleLauncher/actions/workflows/docs.yml)
[![Wiki](https://img.shields.io/badge/docs-GitHub%20Wiki-blue)](https://github.com/purelogiccode/SimpleLauncher/wiki)

# 🎮 Simple Launcher

**A free, open-source emulator frontend for Windows, Linux and macOS.** Organize your ROM
collection, let Easy Mode download and configure the emulators, and launch games with
RetroAchievements, gamepad navigation, favorites and play history - plus your PC store games on
Windows, Linux and macOS.

[**⬇ Download the latest release**](https://github.com/purelogiccode/SimpleLauncher/releases/latest) ·
[Quickstart](docs/03-quickstart.md) ·
[FAQ](docs/faq.md) ·
[Compare](docs/comparison.md) ·
[Privacy](docs/privacy.md)

---

## 📥 Install (Windows)

**Recommended - the installer.** Download `SimpleLauncher-{version}-win-x64-setup.exe` (or
`-win-arm64`) from the [latest release](https://github.com/purelogiccode/SimpleLauncher/releases/latest)
and run it. It installs for your Windows account under `%LocalAppData%\SimpleLauncher`, adds Start
Menu shortcuts, and downloads the [.NET 11 runtime](https://dotnet.microsoft.com/download)
only when it is missing (that runtime step asks for administrator approval; the app install does not).
Older releases only include the portable ZIP; use the ZIP steps in that case.

**Portable ZIP.** Prefer no installer? Download `release_{version}_win-x64.zip` (or `-win-arm64`),
extract it to a writable folder such as `C:\Games\SimpleLauncher` (not `C:\Program Files`), and run
`SimpleLauncher.exe`. The Windows release now ships the Avalonia app under that name; the frozen
WPF reference was archived at tag `wpf-reference-archive` and is no longer in the source tree,
built by CI, or bundled.

No account is needed either way. Uninstalling removes the program files but **keeps your settings,
game lists and media**; delete the install folder afterwards to remove everything. Newer releases
also publish `SHA256SUMS.txt`; verify a download with `Get-FileHash` (Windows) or
`sha256sum -c` (Linux/macOS) before running it.

**Linux:** use the **AppImage** (no runtime needed), the **Flatpak**, or the portable tar.gz/ZIP
with the .NET 11 runtime - see [Linux packages](docs/19-linux-packages.md).
**macOS (Apple Silicon):** open the DMG and drag **Simple Launcher** to Applications - see
[macOS package](docs/20-macos-packages.md).

---

## 🚀 Your first system in three steps

1. **Start the app.** With no systems configured, the first-run wizard opens.
2. **Pick a system.** Easy Mode downloads its emulator and core (and an optional image pack).
3. **Add your ROMs** to the folder shown, then launch the game from the grid.

You can skip the wizard and use **Easy Mode** or **Edit System** later. Simple Launcher does not
include ROMs, ISOs or BIOS files - use your own legally obtained dumps.

---

## 🎬 20-second tour

[![20-second tour of Simple Launcher](https://purelogiccode.github.io/SimpleLauncher/media/demo.gif)](https://purelogiccode.github.io/SimpleLauncher/media/demo.mp4)

System selection, grid and list libraries, PC store games and RetroAchievements - or
[open the MP4](https://purelogiccode.github.io/SimpleLauncher/media/demo.mp4).

---

## 📸 Screenshots

![System selection screen](screenshot.png)

![Game library in grid mode](screenshot2.png)

![Game library in list mode](screenshot3.png)

![RetroAchievements window](screenshot4.png)

![RetroAchievements game progress](screenshot5.png)

---

## ✨ Why Simple Launcher?

- **One-click setup.** Easy Mode downloads and configures the emulator, core and image pack for
  the system you choose.
- **Windows, Linux and macOS.** The Avalonia app runs natively on x64 and ARM64 Linux and on
  Apple Silicon, not only Windows.
- **RetroAchievements built in.** Browse profiles, filter games by hash, and (on Windows) inject
  credentials into supported emulators automatically.
- **Retro and PC libraries together.** Scan 11 storefronts on Windows (Steam, Epic, GOG, Amazon
  and more), Steam/Heroic/Lutris/itch.io/`.desktop` games on Linux, and Steam/Epic/GOG/itch.io,
  native `.app` bundles and CrossOver bottles on macOS - alongside your emulated systems, with
  one search and one play history.
- **Only the helpers you need.** CHD/Xbox/archive mounting, 7-Zip extraction and
  RetroAchievements hashing ship with the app; the optional GUI tools are separate downloads.
- **Free and open.** GPLv3, no ads, no account, and no third-party analytics. See the
  [Privacy Policy](docs/privacy.md) for the small amount of data the app does send.

Want the longer story, including where the other frontends are stronger? Read the
[honest comparison](docs/comparison.md) with LaunchBox, ES-DE, RetroBat and Playnite.

---

## 📚 Documentation & help

| | |
|---|---|
| [Quickstart](docs/03-quickstart.md) | Install, first launch, Easy Mode, folder layout |
| [FAQ](docs/faq.md) | Runtime, Dokan/FUSE, saves, offline use, updates, Steam Deck |
| [Comparison](docs/comparison.md) | Simple Launcher vs LaunchBox, ES-DE, RetroBat and Playnite |
| [Privacy](docs/privacy.md) | What stays local, what is sent, how to disable reports |
| [Documentation site](https://purelogiccode.github.io/SimpleLauncher/docs.html) | The full guides with a labeled side menu |
| [Wiki](https://github.com/purelogiccode/SimpleLauncher/wiki) | The same guides in wiki form, plus the [emulator parameters](https://github.com/purelogiccode/SimpleLauncher/wiki/parameters) reference |
| [Changelog](SharedAssets/WhatsNew.md) | Release history, also available in-app via **Help -> Update History** |
| [Bug reports](https://github.com/purelogiccode/SimpleLauncher/issues) | Use the in-app Support Window or GitHub Issues |

---

<details>
<summary><strong>Full feature list</strong> (click to expand)</summary>

### 🚀 Performance & Core Infrastructure
* **Unified Settings Database:** One SQLite `settings.dat` stores settings, favorites, play history, and systems with automatic migration of legacy XML/dat files; if the bundled SQLite engine cannot load (for example when an application-control policy blocks it), the app keeps working and saving through those legacy files instead of failing
* **MessagePack Engine:** High-speed MessagePack serialization for near-instant settings loading
* **Native ARM64 Support:** ARM64 builds of the app and its runtime helpers for Windows on ARM (Surface Pro, Snapdragon X Elite) and Linux ARM64, alongside x64. The Windows ARM64 (Avalonia) and Linux ARM64 (portable tarball + AppImage) bundles are validated on real ARM64 hosts.
* **Asynchronous Architecture:** Multi-threaded game scanning and validation with a fluid UI - the Avalonia app shows the system-selection grid immediately and refreshes library counts in the background
* **Virtualized Game Grid:** Only the visible card rows are created (Avalonia.Labs VirtualizingWrapPanel), and covers decode off the UI thread through a shared, byte-budgeted LRU cache. Cover folders are indexed once and refreshed when files change, so large libraries stay responsive
* **Fast Arcade Libraries:** Group-by-folder detection no longer probes every entry, cards build in parallel and fuzzy cover matches are cached - a 43.9k-entry MAME set loads in seconds instead of minutes
* **Fast Startup:** the system grid renders without waiting for a full ROM count scan or per-system file watchers; that work starts when you open a system, and system icons decode just after the first frame
* **Single Instance Enforcement:** Only one Simple Launcher instance runs at a time; launching another brings the running window to the foreground (legacy WPF installs share the same guard during migration)
* **Elevation Detection:** Automatically detects games requiring Administrator privileges
* **Startup Validation:** Detects if running from temporary folders and prompts for proper extraction
* **Secure Connections:** All metadata and image downloads use TLS 1.2/1.3
* **Resilient Saving:** File locks retry with exponential backoff before the portable LocalAppData fallback; atomic writes go through a shared temp-file writer; credential-protection failures abort the save instead of overwriting stored secrets; failed database reads suppress saves so empty snapshots cannot wipe favorites/history; partial settings imports preserve missing keys; expected lock/permission/I/O conditions are classified at Information while genuine SQL/schema defects stay errors; concurrent legacy migration is serialized per database path
* **Safe Startup and Cleanup:** UI-affine startup work stays on the UI thread and observes the shutdown token; mount, extraction, conversion and temp-resource cleanup runs on failure, timeout and cancellation (ISO dismounts only after a mount command actually started, XISO/FUSE/CHD process kills wait cleanly, 7za fallback files are tracked per run); archive traversal checks reject all-dot/space segments and follow macOS's case-insensitive filesystem rules; ScummVM output capture is thread-safe
* **Expected-Condition Reporting:** Non-success RetroAchievements/classification responses, malformed update metadata, missing Stats configuration, locked storefront databases/shortcuts, RetroArch path-character permission failures, missing extraction inputs/files and browser/folder-open failures log at Information/Debug so they stay out of bug reports; unexpected defects remain errors, and storefront scans isolate per-game failures
* **Reliable Recovery and Views:** Window-selection screenshots and temp-folder prompts honor their dialogs; downloads use operation-scoped stop gates; dismissing required-file or corrupt-data prompts shuts down cleanly; watcher/cover refreshes reload the correct system/favorites/RetroAchievements view without stale searches; Games Per Page repaginates in place; RetroAchievements hash reuse checks paths, sizes and timestamps, cancels superseded checks/filters and keeps current loading state; expected image/global-stats IO failures stay quiet; unsafe cover-catalog slugs are rejected; path/database rules follow macOS's case-insensitive filesystem

### 🎮 Deep Emulator Integration
* **Configuration Injection:** Manage and inject settings directly into 20+ popular emulators:
  - Ares, Azahar, Blastem, Cemu, Daphne, Dolphin, DuckStation, Flycast, MAME, Mednafen, Mesen, PCSX2, Raine, Redream, RetroArch, RPCS3, Sega Model 2, Stella, Supermodel, Xenia, Yumir
* **Universal CHD Support:** Built-in **CHDMounter** utility brings CHD support to emulators without native support - Dokan/WinFsp on Windows, FUSE 3 on Linux (falls back to on-the-fly conversion when FUSE is unavailable):
  - RPCS3, Xemu, Xenia, Cxbx-Reloaded, Mednafen, PCSX Redux, 4DO, Gens, Blastem, Yabause, Mesen, FinalBurn Neo, FinalBurn Alpha, Raine, CD-i Emulator, Tsugaru
* **On-the-Fly Mounting:** Launch games directly from compressed (`.zip`) or disk image (`.iso`, `.xiso`) files using **Dokan** integration (Windows); PS3 `.7z` archives with a wrapped `PS3_GAME` folder (or a nested disc image) launch through RPCS3, including a 20-second mount-readiness retry. Xbox games in every SimpleXisoDrive container (`.iso`/`.xiso`/`.cso`/`.zar`, plus Xbox-ISO `.chd`) mount through **SimpleXisoDrive** for Xemu (virtual `image.iso`) and Cxbx-Reloaded (mounted `default.xbe`). On Linux the Avalonia app mounts ZIP/7z/RAR launches through **SimpleZipDrive** (FUSE 3) and Xbox images through **SimpleXisoDrive** (FUSE 3), mounts CHD images through **CHDMounter**/FUSE, and keeps temp-extraction and managed conversion as automatic fallbacks - no Dokan needed
* **Expert Mode:** Granular control over launch parameters, multiple ROM paths per system, and custom environment variables
* **Format Conversion:** Managed CHD/PBP conversion and archive extraction (7z/ZIP/RAR) with integrity checks; XISO/CSO/ZAR images are mounted directly instead of converted
* **File Mounting Strategies:** Advanced strategies for Xbox images (`.iso`/`.xiso`/`.cso`/`.zar`/`.chd`), CHD (mount or convert), ZIP/7z/RAR (mount or extract), DOSBox `imgmount`, PBP-to-CUE, and CHD-to-CUE conversions

### 🏆 RetroAchievements (RA) Integration
* **Rich User Profiles:** View RA stats, recently played games, and global rankings directly in the UI
* **Auto-Credential Injection (Windows):** Automatically syncs RA login to supported emulators (PCSX2, DuckStation, PPSSPP, RetroArch); the Emulator Integration UI is hidden on Linux/macOS
* **Advanced Hashing:** Built-in logic for precise hashes for complex systems (PS1, Saturn, Dreamcast)
* **Hash-Based Compatibility Filter:** The RA filter button matches games by file hash (scanned in the background and cached per system in `%LocalAppData%\SimpleLauncher\RetroAchievementsHashes\`), replacing unreliable filename matching
* **Nintendo Wii Support:** Full support for Wii RetroAchievements
* **Expanded System Aliases:** Better matching for NEC PC-FX, SNES MSU1, and many more systems
* **RA Data Fetcher Tool:** Separate tool for fetching RetroAchievements data

### 📂 Library Management & Game Scanning
* **Dual View Modes:** Toggle between visual **Grid View** with customizable aspect ratios and detailed **List View** with sortable metadata
* **Modern Game Store Integration:** Automatic scanning for games from Microsoft Store (Windows Apps), Steam (including non-Steam shortcuts), Epic Games Store, GOG, Amazon Games, Battle.net, EA App, Humble Bundle, itch.io (read directly from `butler.db`), Rockstar Games, and Uplay on Windows; Steam (native and Flatpak, including non-Steam shortcuts), Heroic (Epic/GOG/Amazon), Lutris, itch.io and `.desktop` games on Linux; Steam, Epic, GOG, itch.io, native `.app` bundles and CrossOver bottles on macOS. A Windows scan follows Playnite 10.65's install rules (fully installed only, primary play tasks, manifest launch URLs).
* **Fuzzy Image Matching:** Intelligent algorithm to find cover art even with imperfect filename matches
* **Missing-Cover Download:** **Edit System → Download Missing Covers** checks the selected system locally and fetches only the missing art from the project's own R2 catalog (80 systems / 121,812 covers, PNG with transparency preserved); existing covers are never overwritten, and a legacy white JPEG is repaired by adding the transparent PNG beside it
* **Import From Other Frontends:** **Edit System → Import Library** reads LaunchBox 14, ES-DE 3.5 and Playnite 10 libraries (ES-DE settings/custom systems included; Playnite directly from its LiteDB database, with Playnite closed) to create systems and ROM folders and to import box art, favorites, play counts, play time and last-played dates. Re-importing is idempotent; existing emulators are preserved, platform names merge into the canonical systems and the source frontend is never modified
* **Play History Tracking:** Detailed logs of play count, total playtime, and last played timestamps
* **Global Search:** Advanced search engine supporting `AND`/`OR` operators across the entire multi-system library
* **Favorites System:** Mark and organize favorite games with persistent storage
* **Gamepad Navigation:** Full navigation support for Xbox and PlayStation controllers
* **Pagination System:** Efficient handling of large game libraries with batch loading

### 🎨 Customization & UI Features
* **Multiple Themes:** **Midnight** (Deep Blue), **High Contrast**, and Adaptive mode syncing with Windows Light/Dark settings
* **Filename Preferences:** "Clean Up" filenames in Grid View or hide filenames entirely for a pure box-art look
* **Font Size Control:** Customize filename and machine-name font sizes in game buttons
* **Separate Thumbnail Sizes:** Independent zoom controls for system selection and game view
* **Aspect Ratio Control:** Customize game button aspect ratios
* **Sound Configuration:** Customizable sound effects for UI interactions
* **Tray Icon Support:** Minimize to the system tray with quick access
* **Right-Click Context Menus:** Extensive context menu options for games and systems
* **Filter Menu System:** Advanced filtering options for game libraries

### 🛠️ Bundled Runtime Helpers
Simple Launcher ships only the components it calls automatically while launching games:
* **CHDMounter:** mounts CHD images for emulators without native support
* **SimpleXisoDrive:** mounts Xbox images (XISO/CISO/ZAR/CHD)
* **SimpleZipDrive:** mounts ZIP/7z/RAR/TAR archives
* **RetroAchievementsSharp:** calculates RetroAchievements hashes
* **7-Zip:** compression/decompression fallback

The optional converter, cover-art, validation and batch-file GUI tools are no longer bundled;
they remain available as separate downloads from their own repositories.

### 🔧 Advanced Features
* **Easy Mode:** One-click automatic download and configuration of emulators for chosen systems
* **System Selection Screen:** Visual system selection with customizable thumbnails
* **Gamepad Dead Zone Configuration:** Customize controller dead zones for precise navigation
* **Fuzzy Matching Configuration:** Adjust matching thresholds for cover art and metadata
* **Play Time Tracking:** Refactored from strings to seconds for better accuracy
* **Global Statistics:** View usage statistics and play time across all systems
* **Image Viewer:** Built-in image viewer for game art and screenshots
* **Debug Window:** Advanced debugging and error-reporting interface
* **Update System:** Built-in updater with a resilient update check (GitHub `releases/latest` with multi-source fallback when GitHub is unreachable or rate-limited) and one shared `Updater.exe` that updates the app and relaunches it; legacy WPF installs are migrated to the new Avalonia `SimpleLauncher.exe` on update. Updates are refused when the app runs from a WinRAR/7-Zip temporary folder, interrupted swaps are recovered safely, and transient file locks/access denials are retried
* **Multi-language Support:** 18 languages with a localization system
* **Accessibility Features:** Automation properties, access keys, and high contrast mode

### 📊 Supported Systems (100+ Systems)
- **Nintendo:** NES, SNES, N64, GameCube, Wii, Wii U, Switch, Game Boy, GBC, GBA, DS, 3DS, Virtual Boy, Famicom, Satellaview, 64DD
- **Sony:** PlayStation 1-4, PSP, PS Vita
- **Microsoft:** Xbox, Xbox 360, Windows, DOS
- **Sega:** Master System, Genesis, Saturn, Dreamcast, Game Gear, SG-1000, Model 3, Naomi, Naomi 2, Atomiswave
- **Arcade:** MAME, FinalBurn Neo, FinalBurn Alpha, Raine
- **Retro Computers:** Amiga, Amstrad CPC, Commodore 64, Commodore 128, ZX Spectrum, MSX, MSX2, Sharp X68000, NEC PC-88
- **Classic Consoles:** Atari 2600-7800, Jaguar, Lynx, ColecoVision, Intellivision, Neo Geo, Neo Geo CD, TurboGrafx-16, PC Engine, 3DO, CD-i
- **Handheld/Mobile:** J2ME (Java ME)
- **Modern Platforms:** ScummVM, Windows Store games, Xbox 360 XBLA

### 💿 CHD Support Matrix
| Emulator | CHD Support | Notes |
|---|---|---|
| 4DO | ✅ Added | 3DO |
| Blastem | ✅ Added | Sega Genesis |
| CD-i Emulator | ✅ Added | Philips CD-i |
| Cxbx-Reloaded | ✅ Added | Original Xbox |
| DOSBox and variants | ✅ Added | Microsoft DOS |
| FinalBurn Alpha | ✅ Added | Arcade |
| FinalBurn Neo | ✅ Added | Arcade |
| Gens | ✅ Added | Sega Genesis |
| Kega Fusion | ✅ Added | Sega Genesis |
| Mednafen | ✅ Added | Multi-system |
| Mesen | ✅ Added | NES, SNES |
| PCSX-Redux | ✅ Added | PlayStation 1 |
| Raine | ✅ Added | Arcade |
| RPCS3 | ✅ Added | PlayStation 3 |
| Tsugaru | ✅ Added | FM Towns |
| Xemu | ✅ Added | Original Xbox |
| Xenia | ✅ Added | Xbox 360 |
| Yabause | ✅ Added | Sega Saturn |

### 💻 Technical Specifications
* **Framework:** .NET 11 (Avalonia; the frozen WPF reference is archived at tag `wpf-reference-archive`, outside the source tree, solution and CI)
* **Language:** C# 15
* **Data Serialization:** Unified SQLite `settings.dat` (settings, favorites, play history, systems), MessagePack (RA/MAME/history databases) & XML (legacy migration)
* **Dependencies:** Avalonia 12.2 + Avalonia.Labs (UI), SharpCompress 1.0 (archives), DokanNet (mounting), NAudio 22 + NLayer (audio; managed MP3/WAV on Linux/macOS), MessagePack 4, LiteDB 5.0.21 (Playnite import), Serilog 4, YamlDotNet, Tomlyn, PBPSharp - RetroAchievements hashing is delegated to the bundled `RetroAchievementsSharp` CLI tool (`tools\RetroAchievementsSharp\`)
* **Architecture:** Modular service-based architecture with dependency injection
* **Tests:** Avalonia fast suite plus a cross-platform slow suite; the archived WPF reference is outside the source tree, solution and CI
* **Storage:** Unified SQLite `settings.dat`; legacy `settings.xml` / `favorites.dat` / `playhistory.dat` / `system.xml` are migrated automatically on first launch

</details>

---

## 🌐 Localization

Simple Launcher is translated into **18 languages**: English, Spanish, French, German, Italian,
Portuguese (BR), Russian, Chinese (Simplified), Japanese, Korean, Arabic, Bengali, Hindi,
Indonesian, Dutch, Turkish, Urdu, and Vietnamese.

---

## 🤝 Contributing & support

* **Bug reports:** use the built-in **Support Window** or [GitHub Issues](https://github.com/purelogiccode/SimpleLauncher/issues).
* **Documentation:** [documentation site](https://purelogiccode.github.io/SimpleLauncher/docs.html) and [GitHub Wiki](https://github.com/purelogiccode/SimpleLauncher/wiki) - guides, runtime-helper usage, and `parameters.md` with official emulator download links.
* **Donate:** if you find this project useful, consider [supporting the developer](https://www.purelogiccode.com/donate).

**⭐ If you like this project, please give it a star on GitHub! ⭐**

---

## 📜 License

This project is licensed under the GPLv3 License - see the [LICENSE](LICENSE.txt) file for
details. Simple Launcher is an emulator frontend and does not provide ROMs, ISOs, or BIOS files.
See the [Privacy Policy](docs/privacy.md) for data handling.
