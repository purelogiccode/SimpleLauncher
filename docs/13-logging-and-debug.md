# 13 — Logging & Debug

> Serilog setup, sinks, the Debug Window, and bug-reporting.
> Related: [04 — Architecture](04-architecture.md) · [08 — UI Layer](08-ui-layer.md)

## Serilog bootstrap

Serilog 4.4.2 (+ `Serilog.Sinks.Async` 2.2.0, `Serilog.Sinks.Debug` 3.0.1, `Serilog.Sinks.File` 8.0.0) is configured in `Composition/AppLogging.cs` (`AppLogging.Configure`, called from `App.axaml.cs`):

- **File sink:** async rolling daily file (`LogEventLevel.Warning` and above) at `PathHelper.ResolveLogFilePath(configuration)` (`%LocalAppData%\SimpleLauncher\error_user.log` by default, or `LogPath` override), 7 days retained.
- **`DebugWindowSink`:** pushes log events to the live Debug Window (buffered; flushed when the window connects).
- **`BugReportApiSink`:** queues Warning+ events for the bug-report API (see below).
- **Fallback:** if Serilog initialization fails, the app falls back to debug output instead of crashing.

`ILogger` (Serilog) is injected everywhere — Core and app projects both have a global `using Serilog;` (see [02 — Projects & Solution](02-projects-and-solution.md)).

## Debug Window

- `DebugWindow` (app): singleton live log viewer; **closing hides the window** instead of destroying it; logging continues; reopening flushes the buffered history.
- Launched via the tray menu / Help menu, or automatically with the **`-debug` command-line flag** (opens alongside the main window).
- The legacy `IDebugLogger`/`NoOpDebugLogger` abstraction was removed. All logging now goes through Serilog `ILogger`/`Log.Logger`.

## Bug report pipeline

`BugReportApiSink` (Core adapter `SimpleLauncher.Core\Services\DebugAndBugReport\BugReportApiSink.cs`, shared implementation `SimpleLauncher.Diagnostics\BugReportApiSink.cs`):

1. **Every Warning-or-higher Serilog event** is queued (bounded, ~100-cap) and submitted to the bug-report API.
2. On **success**: queued logs are deleted.
3. On **failure**: `critical_error.log` (or `error.log` / `error_user.log`) is written locally with environment details.
4. Reports always include `Date`, `Application Name`, `Application Version`, `OS Version`, `Architecture`, `Bitness`, `Windows, Linux or MacOsX Version` (resolved by `OperatingSystemDetails` on all three platforms), `Processor Count`, `Base Directory`, `Temp Path`, then the error and the full inner-exception chain. Payloads are truncated client-side to the API limits (4,000 chars for `message`, 8,000 for `stackTrace`) with a visible marker.
5. The updater uses the same Serilog-only pipeline; its former `BugReportService` (a second, independent reporter) was removed.

The **Support Window** (`SupportWindow` + `SupportViewModel`) is the user-facing entry point: name/email/message validation, "Sending support request…" overlay, POST to the support API, and an emergency return button on the overlay.

### Expected conditions (Information level)

Project policy: expected environment/user conditions are logged at **Information**, never Warning/Error, so they are not forwarded to the bug-report API. Current examples:

- **Audio** — missing `libsndfile`/`libasound`, no usable audio device, a missing/empty configured sound file, or a corrupt/unsupported sound file (`PlaySoundEffects.IsExpectedPlaybackFailure`; MP3/WAV use managed decoders, so the built-in sounds work without native packages).
- **Mounting** — mounting Windows-only disc/archive images ("not supported on this platform") on Linux/macOS; SimpleXisoDrive exiting before the virtual drive appears or timing out (its captured stderr/stdout and exit code are included in the Information log so unsupported images and missing drivers stay diagnosable); SimpleZipDrive/CHDMounter FUSE conditions with automatic extraction/conversion fallbacks.
- **Launching** — invalid/unlaunchable executables (Windows codes 193/216, Unix errno 8/13) and user-canceled elevation prompts.
- **Emulator configuration** — a DuckStation config file that cannot be written (permissions/read-only media): the game launches with the emulator's default settings and the condition is logged at Information instead of being reported as a bug.
- **RetroAchievements data** — a missing or empty `RetroAchievements.dat` (expected on an install without the data pack) is logged at Information; packaged read-only installs prefer the database shipped in the bundle.
- **Statistics API** - HTTP 429/non-success responses, network failures/timeouts in the app and updater, and missing Stats configuration are logged at Information and never reach the bug-report sink.
- **Updates** - GitHub 403/429, download timeouts after retry, updater "process not found", a GitHub release without assets for the current platform (LB-23), malformed/missing release metadata or invalid fallback `version.txt` metadata (`InvalidUpdateMetadataException`) are expected external conditions logged at Information/Debug.
- **Settings database** - a `settings.dat` written by a newer app build (downgrade): migration and saves fail safe at Information, leaving the database and the legacy files untouched (`NewerSchemaVersionException`). A native SQLite library blocked by an application-control policy/antivirus (or missing) is detected once, logged at Information and disables the database for the session, which keeps saving through the legacy XML/dat files; the migration also stays at Information and leaves the legacy files in place. Only expected SQLite environment codes (lock/read-only/permission/I/O/corruption/full/unreadable/not-a-database) are classified as environment failures; constraint/schema/SQL defects remain errors. A valid database that fails to read at startup is preserved and its managers suppress saves for the session instead of writing an empty snapshot; credential-protection failures abort the save (`CredentialProtectionException`) rather than overwriting stored secrets.
- **Files** - missing files on launch/delete, missing extraction archive/temp paths or no matching game file after extraction, a non-writable install/extraction folder (the app shows the move-to-writable-folder guidance; see `ExtractionService`), and expected I/O/lock failures (including wrapped `IOException`/`UnauthorizedAccessException` chains) classified through `UnifiedSettingsDatabase.IsExpectedEnvironmentFailure`. Storefront scans isolate per-game locked shortcut/image failures and missing/locked store databases at Information; browser/folder-open and image-viewer/global-stats expected IO failures stay at Information/Debug.
- **Systems / persistence** - deleting a system whose database/XML file is locked or read-only logs at Information, rethrows so the UI can show an error dialog instead of claiming success, and never files a bug report; legacy settings/favorites/play-history/system saves retry with exponential backoff before the portable LocalAppData fallback. Cover-catalog entries with unsafe slugs (path separators, `:`, other Windows-invalid filename characters or control characters) are ignored at Information.
- **RetroAchievements** - archive hashing/filtering cancelled during shutdown or superseded navigation stays quiet (no Error); network errors, request timeouts, non-success API statuses and Unauthorized responses are logged at Information, with malformed/non-JSON payloads (HTML challenge/maintenance pages) also staying at Information; missing credentials during a window load clears the overlay instead of leaving it stuck.
- **Launching and emulator exits** - RetroArch reporting a permission-denied special-character path is a user-environment condition logged at Information; missing system DLLs, missing MAME ROM sets and other expected post-exit classifications stay at Information. Game-classification API non-success statuses/malformed JSON (EA/Microsoft Store) and RetroArch/launcher path-character errors likewise stay out of bug reports.

## Log locations summary

| Path | Content |
|---|---|
| `%LocalAppData%\SimpleLauncher\error_user.log` | rolling daily Warning+ log (7 days) |
| `%LocalAppData%\SimpleLauncher\error.log` | error-level log |
| `%LocalAppData%\SimpleLauncher\critical_error.log` | written when the bug-report API is unreachable |
| Debug Window (in-app) | live stream via `DebugWindowSink` |

## Related docs

- [04 — Architecture](04-architecture.md) (startup sequence)
- [08 — UI Layer](08-ui-layer.md) (Debug Window, status bar)
- [14 — Testing](14-testing.md) (log-related tests)
