using System.Diagnostics;
using System.Text.Json;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Services.SanitizeInputString;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans native macOS <c>.app</c> bundles in /Applications, ~/Applications and external
///     volumes. Only applications whose Info.plist declares a <c>*-games</c> category are
///     imported, matching Marquee's opt-in rule.
/// </summary>
internal sealed class ScanMacApplications : IGamePlatformScanner
{
    private static readonly HashSet<string> ExcludedBundleIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "com.epicgames.EpicGamesLauncher",
        "com.valvesoftware.steam"
    };

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsMacOS()) return;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in UnixGamePaths.MacApplicationRoots())
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[] apps;
            try
            {
                apps = Directory.GetDirectories(root, "*.app", SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var app in apps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    // GOG bundles are claimed by ScanMacGogGames and get the GOG launch path.
                    if (ScanMacGogGames.HasGogMarker(app)) continue;

                    var info = await ReadInfoPlistAsync(app, logErrors, cancellationToken);
                    if (info is null) continue;
                    var appInfo = info.Value;
                    if (!appInfo.IsGame) continue;
                    if (appInfo.BundleId is not null && ExcludedBundleIds.Contains(appInfo.BundleId)) continue;
                    if (ignoredGameNames.Contains(appInfo.Name)) continue;
                    if (!seen.Add(appInfo.Name)) continue;

                    var title = StoreGameName.RemoveTrademarks(appInfo.Name);
                    if (string.IsNullOrWhiteSpace(title)) continue;

                    await StoreShortcutWriter.WriteUrlAsync(windowsRomsPath, title,
                        StoreShortcutWriter.FileUrl(app));

                    var sanitized = SanitizeInputSystemName.SanitizeFolderName(title);
                    await gameScannerService.FindAndSaveGameImageAsync(logErrors, title, app, sanitized,
                        windowsImagesPath, cancellationToken: cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A locked/inaccessible app bundle or destination is an expected environment
                    // condition; keep scanning the remaining applications.
                    logErrors.Information(ex, "Could not import macOS application '{App}'", app);
                }
                catch (Exception ex)
                {
                    logErrors.Error(ex, "Error processing macOS application '{App}'", app);
                }
            }
        }
    }

    private static async Task<MacAppInfo?> ReadInfoPlistAsync(string appPath, ILogger logErrors,
        CancellationToken cancellationToken)
    {
        var plistPath = Path.Combine(appPath, "Contents", "Info.plist");
        if (!File.Exists(plistPath)) return null;
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            using var process = new Process();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = "/usr/bin/plutil",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            process.StartInfo.ArgumentList.Add("-convert");
            process.StartInfo.ArgumentList.Add("json");
            process.StartInfo.ArgumentList.Add("-o");
            process.StartInfo.ArgumentList.Add("-");
            process.StartInfo.ArgumentList.Add(plistPath);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));

            process.Start();
            // Only the exit wait uses the 5-second timeout token: if plutil exits just before
            // the timeout fires, reading the remaining buffered output must not be cancelled by
            // that timer (which would surface as an unhandled OperationCanceledException and
            // abort the whole macOS scan). Caller cancellation still cancels these reads.
            var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            ObserveReadTask(stdoutTask);
            ObserveReadTask(stderrTask);

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(true);
                }
                catch (InvalidOperationException ex)
                {
                    logErrors.Debug(ex, $"Could not terminate plutil for {plistPath}");
                }

                if (cancellationToken.IsCancellationRequested) throw;
                return null;
            }

            var json = await stdoutTask.ConfigureAwait(false);
            _ = await stderrTask.ConfigureAwait(false);

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(json)) return null;
            return ParseInfoPlistJson(json, appPath);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            logErrors.Information(ex, $"Cannot read macOS Info.plist: {plistPath}");
            return null;
        }
    }

    /// <summary>Parses the JSON produced by <c>plutil -convert json</c>; exposed for tests.</summary>
    internal static MacAppInfo? ParseInfoPlistJson(string json, string appPath)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var bundleId = GetString(root, "CFBundleIdentifier");
            var category = GetString(root, "LSApplicationCategoryType");
            var name = GetString(root, "CFBundleDisplayName") ?? GetString(root, "CFBundleName");
            if (string.IsNullOrWhiteSpace(name))
                name = Path.GetFileNameWithoutExtension(appPath);

            return new MacAppInfo(name, bundleId,
                category?.EndsWith("games", StringComparison.OrdinalIgnoreCase) == true);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? GetString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    /// <summary>
    ///     Observes a redirected-stream read task so killing/disposing a timed-out process
    ///     cannot surface a faulted read as an unobserved task exception.
    /// </summary>
    private static void ObserveReadTask(Task<string>? task)
    {
        if (task is null) return;

        _ = task.ContinueWith(static completed => _ = completed.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}

/// <summary>The Info.plist fields used to classify a macOS application bundle.</summary>
internal readonly record struct MacAppInfo(string Name, string? BundleId, bool IsGame);
