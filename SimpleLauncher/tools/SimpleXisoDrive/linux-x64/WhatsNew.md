# What's New in 1.8.0 (since 1.7.0)

Prepared for the `release_1.8.0` tag. All downloads are framework-dependent and require the .NET
11.0 Runtime plus the platform mount driver.

## Linux packages

- **AppImage, `.tar.gz`, `.deb` and `.rpm`.** Linux x64 and ARM64 builds are now published in all
  four formats. The AppImage is self-contained as an AppImage (the .NET runtime is still required)
  and includes a desktop entry and icon; the `.deb`/`.rpm` install `SimpleXisoDrive` under
  `/usr/bin` with documentation.
- **Native packaging.** Linux packages are built on native x64 and ARM64 runners so AppImage
  runtimes and RPM architecture metadata are correct.
- **Installer dependencies.** The `.deb` declares `libfuse3-3`; the `.rpm` declares `fuse3-libs`.
  Both recommend the .NET 11 runtime.

## macOS packaging

- **Apple-silicon `.dmg`.** macOS releases now ship as a single `osx-arm64.dmg` for Apple silicon.
  macOS Intel builds are no longer published; build from source if needed.

## Windows packaging

- **Unchanged zip layout.** Windows x64 and ARM64 releases remain portable `.zip` archives with the
  single-file executable and documentation.

## Release engineering

- **Native release matrix.** Windows packages build on Windows, Linux packages build on native
  Ubuntu x64/ARM64 runners, and the macOS dmg builds on an Apple-silicon runner.
- **Writable log fallback.** Installed packages and AppImages write logs and local error reports to
  the per-user application-data directory when the executable folder is read-only; portable builds
  keep writing next to the executable.
- **Dependency and test state.** The 1.7.0 platform and Dokan fixes remain in place. The app suite
  is **448 tests** (414 core + 34 Unix) on .NET 11.

# What's New in 1.7.0 (since 1.6.0)

Prepared for the `release_1.7.0` tag. Framework-dependent `win-x64`/`win-arm64`,
`linux-x64`/`linux-arm64` and `osx-x64`/`osx-arm64` builds require the .NET 11.0 Runtime (the base
runtime; the Desktop Runtime also works but is not required).

## Platform and language

- **.NET 11.** All five projects now target `net11.0` (`net11.0-windows` for the Windows app and
  core tests). The bundles remain framework-dependent, so the .NET 11.0 Runtime is required.
- **C# 15.** Every project builds with `LangVersion` 15, and `global.json` pins the .NET 11 SDK
  (`11.0.0`, `rollForward: latestMajor`).
- **Single-file publish restored.** XISOSharp 2.x's build-time `Microsoft.NET.ILLink.Tasks` 11.0.0
  dependency now matches the .NET 11 SDK, so the six framework-dependent single-file bundles publish
  without the `NU1605` package-downgrade error.

## Dokan compatibility

- **Outdated Dokan runtimes are detected before mounting.** DokanNet 2.3 calls
  `DokanRegisterWaitForFileSystemClosed`, which was introduced in Dokan 2.1.0. The application now
  checks the installed `dokan2.dll` for that export and exits with upgrade instructions instead of
  starting a mount that would crash on a background thread.
- **Clear update prompt.** When the runtime is too old, the Windows front end shows the installed
  version, requires Dokan 2.1.0 or newer, and offers to open the Dokan releases page. The check is
  logged at Information level, so it is not reported as an application bug.
- **No false outage for newer runtimes.** Compatibility is decided by the exported entry point, not
  only by the file version, so newer Dokan builds and custom packaging keep working.

## Dependencies and fixes

- **XISOSharp 2.2.0.** Updated from 1.8.0 through the 1.9 and 2.x releases. Single-file
  XBLA/XBLIG STFS packages are now detected as `XisoImageFormat.Stfs`; SimpleXisoDrive normalizes
  that refusal to `InvalidImageException` so the existing "file table, not a disc image" guidance is
  preserved.
- **CHDSharp 1.7.3, Serilog 4.4.1.** Dependency refresh with no application API changes.
- **Build and test tooling.** Meziantou.Analyzer 3.0.344, Microsoft.NET.Test.Sdk 18.12.0 and
  coverlet.collector 10.1.1, all running on the .NET 11 SDK.
- **Tests.** The app suite is **448 tests** (414 core + 34 Unix), including Dokan export probing,
  the outdated-runtime update message and the STFS regression.

# What's New in 1.6.0 (since 1.5.2)

Prepared for the `release_1.6.0` tag. Framework-dependent `win-x64`/`win-arm64`,
`linux-x64`/`linux-arm64` and `osx-x64`/`osx-arm64` builds require the .NET 10.0 Runtime (the base
runtime; the Desktop Runtime also works but is not required).

## Xbox 360 GOD/SVOD mounting

- **Mount GOD/SVOD containers.** Pass the content-hash header, its `.data` fragment directory, or a
  parent folder that contains exactly one header. The XDVDFS game partition is mapped on demand
  through `XisoImageSource.OpenRead` (StfsSharp-backed); no extraction or temporary files.
- **`--image-iso` for GOD.** The decompressed logical image is exposed as `image.iso` for emulators
  that only accept a disc image.
- **Path resolution.** An explicit `.data` directory resolves to its sibling header, and a directory
  containing a single GOD header resolves to that header. STFS packages are rejected with a clear
  error because they are a file table, not a disc image.

## Dependencies and internals

- **XISOSharp 1.8.0.** Path-based mounts now use the open-once `XisoImage` facade and
  `XisoImageSource` detection (ISO, split ISO, CISO, CCI, GOD/SVOD). Renamed sector images keep
  mounting through a content fallback.
- **StfsSharp 1.0.0.** A direct dependency for the GOD/SVOD reader (`GodHeader`), matching the
  package XISOSharp has used since 1.8.0.
- **CCI/CCIM input.** Path resolution recognizes `.cci` and XISOSharp's `XisoImageSource` performs
  split discovery (including multi-digit parts and standalone numeric names); CCISharp remains a
  transitive dependency of XISOSharp rather than an application-level API.

## Reliability and fixes

- **Renamed containers keep `--image-iso`.** A plain ISO renamed to `.cso`/`.zar`, a CISO renamed
  to `.zar`, and a CCI renamed to `.zar` now expose the correct decompressed image through
  `image.iso`; the raw-image source uses the same content fallback as the volume.
- **Renamed CCI images mount.** A CCI container whose extension does not match its content is
  detected by its container magic instead of being read as a plain sector image.
- **Clear STFS rejection.** Single-file Xbox 360 STFS packages (XBLA/XBLIG) report that they are a
  file table, not an XDVDFS disc image, instead of the generic "not a valid Xbox ISO" error.
- **Tests.** The app suite is **446 tests** (412 core + 34 Unix), including synthetic GOD header,
  `.data` folder, parent-folder resolution, `--image-iso` and CCI path/mount coverage, plus
  regression tests for renamed sector containers and the STFS error.

# What's New in 1.5.2 (since 1.5.1)

Prepared for the `release_1.5.2` tag. Framework-dependent `win-x64`/`win-arm64`,
`linux-x64`/`linux-arm64` and `osx-x64`/`osx-arm64` builds require the .NET 10.0 Runtime (the base
runtime; the Desktop Runtime also works but is not required).

## FUSE library as a package

- **`LibFuseSharp` 1.0.1 is now the single source of truth.** The vendored `FuseSharp` project was
  removed; `SimpleXisoDrive.Unix` pins the MIT-licensed `LibFuseSharp` NuGet package
  (`net8.0`/`net9.0`/`net10.0`). Library source, tests and releases live in
  <https://github.com/purelogiccode/LibFuseSharp>.
- **Clean external unmounts remain.** The package carries the `ENODEV` handling (exit code 0 after
  `init`) and the `readdir` `ENOTDIR` behavior shipped in 1.5.1.
- **Library override.** Use `LIBFUSESHARP_LIBRARY` to point at a custom FUSE library; the legacy
  `SIMPLEXISODRIVE_FUSE_LIBRARY` name is still honored.

## Repository and tests

- **No vendored copy.** The `FuseSharp/` folder and the duplicated library tests were removed from
  this repository; the solution and build now use the package.
- **Test split.** The 55 FUSE library tests now live in the LibFuseSharp repository. The app suite
  is **429 tests** (395 core + 34 Unix), including the `FuseVolumeAdapter` integration tests.

## Documentation

- Refreshed the FuseSharp page, Building, Testing, Architecture, Glossary and both side menus for the
  package/repository split.
- Added the library release routine to `AGENTS.md`; corrected the 1.5.1 release notes to reference
  `LibFuseSharp` (MIT).

# What's New in 1.5.1 (since 1.5.0)

Prepared for the `release_1.5.1` tag. Framework-dependent `win-x64`/`win-arm64`,
`linux-x64`/`linux-arm64` and `osx-x64`/`osx-arm64` builds require the .NET 10.0 Runtime (the base
runtime; the Desktop Runtime also works but is not required).

## Reliability

- **External unmounts are clean.** `umount`, `fusermount3 -u` and Finder eject close the FUSE device;
  `fuse_loop` reports `ENODEV`, which is now treated as a normal end of the session once `init` ran.
  The process exits with code 0 and logs "The volume was unmounted externally." instead of
  reporting a failure.
- **`readdir` on a file returns `ENOTDIR`.** Directory listings now distinguish a missing path
  (`ENOENT`) from a path that is a regular file (`ENOTDIR`), matching POSIX expectations.
- **No duplicate FUSE failure reports.** A failed session is logged once at the right severity by
  the mount layer; the front end no longer emits a second error report for the same failure.
- **Correct FUSE entry point per platform.** Linux uses `fuse_new` with the `fuse_new_31` fallback;
  macOS tries `fuse_new_31` first, matching macFUSE's exported symbols.

## FuseSharp library

- **Published as `LibFuseSharp`.** The standalone library multi-targets `net8.0`, `net9.0` and
  `net10.0`, carries full NuGet metadata (MIT license, project/repository URLs, tags, README). The
  app consumes the package from 1.5.2 onward.
- **Side-effect-free capability probe.** `FuseAvailability.Check(out libraryPath, candidates,
  printInstructions: false)` lets callers test FUSE availability without printing installation
  guidance.
- **External unmounts are clean.** `fuse_loop` returning `ENODEV` after `init` ends the session with
  code 0 instead of reporting a failure.
- See the [FuseSharp page](https://purelogiccode.github.io/SimpleXisoDrive/FuseSharp.html) and the
  [LibFuseSharp README](https://github.com/purelogiccode/LibFuseSharp) for installation and API
  details.

## Dependencies

- CHDSharp **1.5.2**, XISOSharp **1.4.4**.
- Microsoft.NET.Test.Sdk **18.11.0**, xunit.runner.visualstudio **4.0.1**.
- Meziantou.Analyzer **3.0.317**, Roslynator.Analyzers **5.0.1**.

## Documentation and automation

- **Two published renderings, one source.** `docs/` is the single source of truth: `pages.yml`
  builds and deploys the GitHub Pages site, and `wiki.yml` mirrors the pages (including
  `_Sidebar.md`) to the GitHub wiki. Both side menus are kept in sync.
- **Security policy and reporting.** Added `SECURITY.md`; private vulnerability reporting, code
  scanning, secret scanning and push protection are enabled on the repository.
- **Release runbook.** Added `AGENTS.md` with the complete checklist for cutting and deploying a
  release.
- **Docs corrected.** Release history now records 1.5.0 as released, and version, test-count,
  dependency and bundle-content references were refreshed for 1.5.1.

## Tests

- The suite grew to **484 tests**: 395 in `SimpleXisoDrive.Tests` and 89 in
  `SimpleXisoDrive.Unix.Tests`. New `FuseSessionResultTests` cover clean external unmounts
  (`ENODEV` after `init`), real loop failures and zero-result sessions.

# What's New in 1.5.0 (since 1.4.0)

Prepared for the `release_1.5.0` tag. Framework-dependent `win-x64`/`win-arm64`,
`linux-x64`/`linux-arm64` and `osx-x64`/`osx-arm64` builds require the .NET 10.0 Runtime (the base
runtime; the Desktop Runtime also works but is not required).

## Startup experience

- **Update checks run immediately.** The GitHub release check runs at startup on both front ends,
  before argument handling and mounting. A newer release is offered through the native message box
  (Windows) or the console prompt (Linux/macOS); non-interactive runs print the version and URL
  instead of showing a dialog, so scripts never block.
- **Missing Dokan offers the download page.** When `dokan2.dll` (runtime) or `dokan2.sys` (driver)
  is missing, the Windows front end warns and offers to open the Dokan releases page. A missing
  runtime still exits with code 1; a missing driver warns and lets mounting proceed.
- **Help is instant and offline.** `-h`/`--help` prints the usage text and exits with code 0 before
  the update check, launch statistics, or the Dokan/FUSE probe.
- **Usage before the backend probe.** A run without arguments prints the usage text and the
  drag-and-drop hint even when Dokan/FUSE is not installed.

## Windows command line

- **Options may appear before or after the mount path**, matching the Unix front end
  (`SimpleXisoDrive.exe game.iso -d Z:` works).
- **A single image argument with options stays in drag-and-drop mode** (`game.iso -i`), with
  `--launch` implied.
- **Folder mount paths are validated up front**: a missing folder is reported before Dokan is
  invoked (drive letters are created by Dokan and are exempt).
- **The administrator warning now covers `Z:` as well as `Z:\`.**

## Reliability

- **Read failures are I/O errors, not silent EOF.** A failed read now maps to `DokanResult.Error`
  on Windows and `-EIO` on Linux/macOS instead of returning a truncated result; short reads from
  the XISO layer are detected as truncation.
- **ZArchive reader access is serialized**, so Explorer browsing and an emulator reading the same
  mount cannot corrupt the archive reader state.
- **Case-sensitive entry caches** keep case-only-distinct names apart on case-sensitive file
  systems while the case-insensitive library lookup still serves any spelling on Windows.
- **The XISO explorer handle is released** when the volume descriptor cannot be read, and
  `ReaderOwningVfsVolume` disposal is idempotent.
- **Lookup misses are classified.** Paths that do not exist in the image (which Windows routinely
  probes, for example `\System Volume Information`) are logged at Debug level and are no longer
  forwarded to the bug report API.

## FuseSharp

- **The FUSE 3 mount layer is now a standalone library.** `FuseSharp` (NuGet package id
  `SimpleXisoDrive.FuseSharp`) contains the high-level mount, the platform interop and the
  availability probe, and has no dependency on `SimpleXisoDrive.Core`.
- **New `IFuseVolume`/`IFuseEntry` abstraction** with POSIX paths; `FuseFileSystem` consumes the
  interface, and the Unix app adapts the Xbox volume through `FuseVolumeAdapter`.
- **Direct use works without the app**: constructing `FuseFileSystem` registers the native library
  resolver itself.

## Logging, diagnostics and reporting

- **Expected user-setup and input conditions no longer auto-report**: missing Dokan/FUSE, missing
  image files, invalid or unsupported images, a failed `explorer.exe`/`xdg-open` launch and a
  failed FUSE session setup are logged below the bug-report threshold. Duplicate error reports
  were removed.
- **Launch statistics are tracked and awaited at shutdown** (up to 5 seconds), matching the bug
  report grace period, and `Process` handles from browser launches are disposed.

## Tests and documentation

- The suite grew to **476 tests**: 395 in `SimpleXisoDrive.Tests` and 81 in
  `SimpleXisoDrive.Unix.Tests`. New coverage includes the read-only access allow list (including
  the volume root), expected-condition logging, `XisoPathNotFound` classification, mount-path
  validation, deterministic FUSE probes, the `FuseVolumeAdapter`, and API failure handling.
- Documentation was refreshed for the new startup flow, CLI behavior and `FuseSharp`; both
  renderings (GitHub wiki and Pages) keep a shared side menu, now including the `FuseSharp` page.

# What's New in 1.4.0 (since 1.3.0)

Prepared for the `release_1.4.0` tag. Framework-dependent `win-x64`/`win-arm64`,
`linux-x64`/`linux-arm64` and `osx-x64`/`osx-arm64` builds require the .NET 10.0 Runtime (the base
runtime; the Desktop Runtime also works but is not required).

## Linux and macOS support

- **New FUSE 3 backend.** The project was split into a shared `SimpleXisoDrive.Core` library plus
  two light front ends: the existing Windows/Dokan app and a new `SimpleXisoDrive.Unix` app that
  mounts through the FUSE 3 high-level API (`libfuse3` on Linux, macFUSE on macOS). Native builds
  are produced for `linux-x64`, `linux-arm64`, `osx-x64` and `osx-arm64`.
- **Command-line mount.** `SimpleXisoDrive <image-file> [mount-path] [options]`. When the mount path
  is omitted, a temporary directory is created and printed; `fusermount3 -u` / `umount`, `Ctrl+C`,
  SIGTERM and SIGHUP all unmount cleanly.
- **Platform-correct ABI.** The FUSE operation table, `struct stat` and `struct statvfs` layouts are
  pinned for Linux x64/aarch64 and macOS, and the library is discovered in the standard locations
  (override with `SIMPLEXISODRIVE_FUSE_LIBRARY`).

## Virtual image.iso (`--image-iso`)

- **New `-i` / `--image-iso` option** adds a synthetic read-only `image.iso` file at the mount root
  while the normal tree stays browsable, so emulators that only accept a disc image (such as xemu)
  can open `<mount>\image.iso`.
- Plain ISO/XISO inputs and CISO `.cso` images (including split `.1.cso` sets) are served on demand:
  CISO blocks are decompressed through the XISOSharp block device, nothing is extracted.
- A ZArchive with a single embedded XISO is served from the embedded image on demand.
- A ZArchive directory tree is synthesized into an XISO **in memory**: the XDVDFS layout
  (volume descriptor, directory tables and file extents) is built with XISOSharp's public layout
  primitives and file data is read from the archive on demand. Nothing is extracted, the mount
  appears immediately, and the synthesized image is byte-identical to
  `XisoWriter.PackFromDirectory` output for the same tree.
- When the mounted image already contains a real `image.iso` file, that file is shown instead of the
  synthetic one.

## Xbox ISO CHD support

- **New `.chd` mounting.** Xbox ISO images stored as CHD are mounted read-only through the
  **CHDSharp** library: hunks are decompressed on demand (CHD V1–V5, all codecs) and the source file
  is never modified.
- **Xbox ISO only.** CD and GD-ROM CHDs are rejected up front, and the decompressed image must parse
  as XDVDFS; anything else fails with
  `"<path>" is not an Xbox ISO CHD (XDVDFS filesystem not found).`
- **`--image-iso` works for CHDs.** The virtual `image.iso` serves the decompressed Xbox image
  (a second independent CHD reader, so raw-image reads never race the volume stream).
- **Renamed CHDs still mount.** A valid CHD with any extension falls back to the CHD path when the
  XISO probe fails.
- The resolver recognizes `.chd` for extensionless paths and directory lookups.

## Reliability and review fixes

- **`image.iso` no longer inflates the reported volume size** for plain ISO/XISO/CISO, CHD and
  embedded-XISO mounts: the raw image is only added to the volume size for a synthesized ZArchive
  tree, where it is genuinely additional content.
- **Renamed files always mount.** `.iso` renamed to `.chd`/`.zar` (and the reverse) falls back to
  content detection instead of failing on the extension mismatch.
- **Bounded caches.** Volume entry and directory-listing caches stop growing at 4096 entries and 512
  listings, so a long-lived mount over a huge tree cannot consume memory without limit.
- **Clean ownership.** Identical-idempotent disposal across volumes and decorators; embedded-XISO
  probes never leak the archive reader; failed opens leave no stale Dokan handle context.
- **FUSE fixes.** macOS uses the exported `fuse_new_31` entry point (macFUSE's libfuse3 is built
  without ELF symbol versioning, so plain `fuse_new` is only a header macro); the `statfs` wake-up
  poke allocates a buffer that covers the macOS structure (2168 bytes vs 120 on Linux); temporary
  mount directories are removed on unmount; and option validation is case-insensitive like the
  Windows front end.
- **Windows update notification never blocks scripts.** The update message box is skipped when input
  or output is redirected or the process is non-interactive; the version and release URL are printed
  instead.
- **Truthful errors.** Locked or unreadable images surface the real I/O exception; only format
  failures are reported as "not a valid image".

## Logging, diagnostics and reporting

- All logging is routed through Serilog with a console level switch (`--debug`) and a rolling file
  sink; `Warning`-and-higher events are archived to `error.log` and forwarded to the bug report API
  with an 8-per-minute rate limit.
- In-flight bug reports are tracked and given a 5-second grace period at shutdown
  (`BugReport.WaitForPendingReportsAsync`), and all API clients (bug reports, launch statistics,
  update check) share one connection pool and TLS configuration.
- Launch statistics and the GitHub update check skip work when the API key is unavailable and never
  forward failures to the bug report API.

## Tests

- The suite grew from 89 to **336 tests**: 286 in `SimpleXisoDrive.Tests` and 50 in
  `SimpleXisoDrive.Unix.Tests`.
- `ChdVfsContainerTests` encodes real CHDs with the CHDSharp encoder and mounts them (rebuilt and
  standard layouts, trees, `--image-iso`, non-Xbox rejection, CD rejection, renamed fallbacks).
- `VirtualXisoImageSourceTests` proves the synthesized ZAR image is byte-identical to the XISOSharp
  whole-image writer for nested trees (sector-crossing files, empty files/directories) and validates
  unaligned reads; `ImageIsoVfsVolumeTests` and `StreamRawImageSourceTests` cover the decorator,
  size policy and stream reads.
- `VfsContainerTests` mounts `.iso`, `.cso`, embedded-XISO `.zar`, tree `.zar` and `.chd` inputs,
  including renamed files and the `--image-iso` option.
- The FUSE suite pins the Linux/macFUSE `fuse_operations` layouts and delegate conventions, covers
  resolver/library probing, mount arguments, path/time/directory helpers, POSIX errno values and
  case-insensitive option validation.

## Documentation

- Every page was refreshed for the cross-platform, CHD and `--image-iso` releases.
- Both renderings now have a side menu: `docs/_Sidebar.md` for the GitHub wiki, and
  `docs/_data/navigation.yml` + `docs/_layouts/default.html` for the published GitHub Pages site.
  The same Markdown serves both, with wiki-style links rewritten for the site at runtime.

# What's New in 1.3.0 (since 1.2.0)

Prepared for the `release_1.3.0` tag. Framework-dependent `win-x64` and `win-arm64` builds require
the .NET 10.0 Runtime (the base runtime; the Desktop Runtime also works but is not required).

This release adds ZArchive (`.zar`) mounting, CISO (`.cso`) image support, moves all XDVDFS parsing
to the **XISOSharp 1.2.0** library, modernizes ZArchive reads on **ZArchiveSharp 1.3.0**, and adds
CI plus a tag-driven release pipeline.

## Mounting

- **ZArchive support.** `.zar` files mount directly: directory-tree archives expose the stored game
  files, and an archive holding a single XISO image mounts that image. Content is read on demand
  through a zstd block cache; nothing is extracted to disk.
- **CISO support.** Compressed `.cso` images mount like plain ISOs, including split `.1.cso` part
  sets; the resolver recognizes `.cso` and treats a numbered part set as a single image.
- **Renamed archives still mount.** A valid ZArchive with any extension (including `.iso`) falls
  back to the archive path when the XISO probe fails.
- **ZArchiveSharp 1.3.0 reader API.** Node-handle enumeration (`TryGetDirEntry`), canonical names
  (`TryGetNodeName`), computed volume size (`TotalUncompressedSize`), seekable entry streams
  (`OpenRead`), shared-read opens, and typed `ZArchiveOpenFailure` reasons in error messages.

## XISO parsing

- **Parsing delegated to XISOSharp 1.2.0.** The in-repo parser (`IsoSt`, `VolumeDescriptor`,
  `FileEntry`, `XisoFsFileAttributes`) was removed. Path-based images use a keep-open `XisoExplorer`
  with a shared read/write handle; images embedded in archives use the `XisoReader` stream APIs.
- **Rebuilt sector-0 images** are detected alongside the standard sector-32 layouts (plain, GLOBAL,
  XGD3, XGD2 hybrid, XGD1), and the app reports the library's parsed attributes, size, and creation
  time.

## Reliability

- **Truthful I/O errors.** Locked or unreadable images now surface the real `IOException`; only
  format failures are reported as "not a valid image". ZArchive open failures keep their type
  (missing file, access denied/read error, invalid path, or bad format).
- **No handle leaks.** The embedded-ISO probe disposes the archive reader when the probe itself
  errors, and the probe stream on a failed validation.
- Directory walks use XISOSharp's hardened TOC traversal: cycle detection, per-table entry limits,
  and rejection of separator-bearing names.
- Reads are clamped to each entry's size, never the image length.
- Every Dokan operation still contains failures, logs them, and returns an error status instead of
  propagating.
- The shared console key-press watcher no longer swallows the key meant for an error prompt.
- The bug report / stats API key is no longer stored in plain text: it is double-encrypted in the
  assembly (AES-256-CBC over a SHA-256 XOR layer) and decrypted once at startup.

## Tests

- The suite grew from 43 to **89 tests**.
- `XisoVfsVolumeTreeTests` covers multi-file and nested images, empty files/directories, reads
  across sector boundaries, clamped reads, attribute mapping, descriptor FILETIMEs, and parallel
  reads in path and stream modes.
- `XboxIsoVfsDokanTests` exercises the Dokan operation layer directly with `MockDokanFileInfo` —
  volume information, `.`/`..` listings, wildcard filtering, `CreateFile`/`ReadFile` semantics, path
  normalization, and read-only denials — with no Dokan driver installed.
- `ResolveImagePathTests` and `VfsContainerTests` cover `.cso` resolution (including split sets),
  locked/missing images, and `ApiKeyProviderTests` verifies the decrypted key without storing it.
- `TestImageFactory` now builds arbitrary nested trees (with `TestImageEntry`) for standard
  sector-32 and rebuilt sector-0 layouts.

## CI and releases

- `.github/workflows/ci.yml` builds and tests every push/pull request to `master` on
  `windows-latest` and uploads TRX results plus Cobertura coverage.
- `.github/workflows/release.yml` runs on `release_*` tags: it verifies the tag against
  `<AssemblyVersion>`, runs the suite, publishes framework-dependent single-file executables for
  `win-x64` and `win-arm64`, packs each as `release_<version>_<rid>.zip` containing only
  `SimpleXisoDrive.exe`, and creates the GitHub release.
- The workflow can also be dispatched manually to produce the same zips as artifacts.

## Docs

- Updated `ReadMe.md` with a CI badge and the building guide; refreshed Architecture,
  Virtual File System, XDVDFS Format, Glossary, Testing, Troubleshooting, Contributing, and Release
  History for the library-based architecture and the new pipeline.
