using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Services.SanitizeInputString;

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Scans for installed EA (Electronic Arts) games via the registry, classifies them via the
///     game-classification API (same as Microsoft Store), and creates shortcuts for confirmed games.
/// </summary>
internal class ScanEaGames : IGamePlatformScanner
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger _logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ScanEaGames" /> class.
    /// </summary>
    /// <param name="logger">The logger instance.</param>
    /// <param name="httpClientFactory">The HTTP client factory for classification API requests.</param>
    public ScanEaGames(ILogger logger, IHttpClientFactory httpClientFactory)
    {
        _logger = logger;
        _httpClientFactory = httpClientFactory;
    }

    /// <inheritdoc />
    public async Task ScanAsync(GameScannerService gameScannerService, ILogger logErrors, string windowsRomsPath,
        string windowsImagesPath, ISet<string> ignoredGameNames, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            const string eaRegKey = @"SOFTWARE\Electronic Arts\EA Core\Installed Games";
            var candidates = new List<EaGameCandidate>();
            var seenContentIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // EA App installs can live in either registry view and, for per-user installs,
            // under HKCU. The old scanner only read HKLM\WOW6432Node.
            var views = Environment.Is64BitOperatingSystem
                ? new[] { RegistryView.Registry64, RegistryView.Registry32 }
                : [RegistryView.Registry32];

            foreach (var view in views)
            {
                foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                {
                    try
                    {
                        using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                        using var eaKey = baseKey.OpenSubKey(eaRegKey);
                        if (eaKey == null) continue;

                        foreach (var contentId in eaKey.GetSubKeyNames())
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            try
                            {
                                using var gameKey = eaKey.OpenSubKey(contentId);
                                if (gameKey == null) continue;

                                var installDir = (gameKey.GetValue("Install Dir") as string)?.Trim('"');
                                if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) continue;
                                if (!seenContentIds.Add(contentId)) continue;

                                var gameName = StoreGameName.RemoveTrademarks(new DirectoryInfo(installDir).Name);
                                if (string.IsNullOrEmpty(gameName) || ignoredGameNames.Contains(gameName)) continue;

                                candidates.Add(new EaGameCandidate
                                {
                                    Name = gameName,
                                    AppId = contentId,
                                    InstallLocation = installDir
                                });
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                logErrors.Information(ex, $"Error processing EA game: {contentId}");
                            }
                            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                            {
                                throw;
                            }
                            catch (Exception ex)
                            {
                                logErrors.Error(ex, $"Error processing EA game: {contentId}");
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        _logger.Debug(
                            $"Cannot enumerate EA registry key {hive}\\{view}\\{eaRegKey}: {ex.Message}");
                    }
                }
            }

            if (candidates.Count == 0) return;

            _logger.Debug($"[ScanEaGames] Found {candidates.Count} EA apps. Sending to classification API...");
            foreach (var c in candidates)
                _logger.Debug($"[ScanEaGames]   -> Sending: Name=\"{c.Name}\" AppId=\"{c.AppId}\"");

            var confirmedGames = await ClassifyGamesViaApiAsync(candidates, logErrors, cancellationToken);

            if (confirmedGames is { Count: > 0 })
            {
                _logger.Debug($"[ScanEaGames] API returned {confirmedGames.Count} confirmed games.");

                Directory.CreateDirectory(windowsRomsPath);

                foreach (var game in confirmedGames)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var sanitizedGameName = SanitizeInputSystemName.SanitizeFolderName(game.Name);
                        var shortcutPath = Path.Combine(windowsRomsPath, $"{sanitizedGameName}.url");

                        var shortcutContent = $"[InternetShortcut]\nURL=origin2://game/launch?offerIds={game.AppId}";
                        await AtomicFileWriter.WriteAllTextAsync(shortcutPath, shortcutContent);

                        await gameScannerService.FindAndSaveGameImageAsync(logErrors, game.Name, game.InstallLocation,
                            sanitizedGameName, windowsImagesPath, cancellationToken: cancellationToken);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        logErrors.Error(ex, $"Error creating shortcut for EA game: {game.Name}");
                    }
                }
            }
            else
            {
                _logger.Debug("[ScanEaGames] API returned no confirmed games. No shortcuts created");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logErrors.Error(ex, "An error occurred while scanning for EA games");
        }
    }

    private async Task<List<EaGameCandidate>> ClassifyGamesViaApiAsync(List<EaGameCandidate> installedApps,
        ILogger logErrors, CancellationToken cancellationToken)
    {
        try
        {
            using var client = _httpClientFactory.CreateClient("GameClassificationClient");

            var requestBody = new
            {
                SoftwareNames = installedApps.ConvertAll(static app => new
                {
                    app.Name,
                    app.AppId,
                    app.InstallLocation,
                    PackageFamilyName = "",
                    LogoRelativePath = ""
                })
            };

            var jsonContent = JsonSerializer.Serialize(requestBody);
            using var content = new StringContent(jsonContent, Encoding.UTF8, "application/json");

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            using var response = await client.PostAsync("api/GameIdentification/IsAGame", content, cts.Token);

            if (!response.IsSuccessStatusCode)
            {
                _logger.Debug($"[ScanEaGames] Game classification API returned status: {response.StatusCode}");

                if (ExpectedHttpStatus.IsExpectedExternalCondition(response.StatusCode))
                {
                    // Expected condition (rate limit or hosting/WAF block): not a bug, keep it
                    // out of the bug report service.
                    logErrors.Information(
                        $"Game classification API returned {response.StatusCode} (expected external condition). Returning empty game list.");
                }
                else
                {
                    // Any non-success server response is an expected external-service
                    // condition for this optional classification lookup, not an app bug.
                    logErrors.Information(
                        $"Game classification API returned status {response.StatusCode}. Returning empty game list.");
                }

                return [];
            }

            var responseJson = await response.Content.ReadAsStringAsync(cts.Token);
            var apiResponse = JsonSerializer.Deserialize<GameClassificationResponse>(responseJson, JsonOptions);

            if (apiResponse?.Games == null)
            {
                _logger.Debug("[ScanEaGames] Game classification API returned null games list");
                return [];
            }

            _logger.Debug($"[ScanEaGames] API deserialized games count: {apiResponse.Games.Count}");
            foreach (var g in apiResponse.Games)
                _logger.Debug($"[ScanEaGames]   <- Received game: Name=\"{g.Name}\" AppId=\"{g.AppId}\"");

            var confirmedGames = apiResponse.Games.Select(static g => new EaGameCandidate
            {
                Name = g.Name,
                AppId = g.AppId,
                InstallLocation = g.InstallLocation
            }).ToList();

            return confirmedGames;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.Debug("[ScanEaGames] Game classification API request timed out. Returning empty game list");
            return [];
        }
        catch (HttpRequestException ex)
        {
            _logger.Debug(
                $"[ScanEaGames] Game classification API network error: {ex.Message}. Returning empty game list.");
            return [];
        }
        catch (JsonException ex)
        {
            // Malformed external API payload: expected external condition, not a bug.
            logErrors.Information(ex, "Game classification API returned an invalid JSON response. Returning empty game list.");
            return [];
        }
        catch (Exception ex)
        {
            _logger.Debug($"[ScanEaGames] Game classification API error: {ex.Message}. Returning empty game list.");
            logErrors.Error(ex, "Failed to classify EA games via API");
            return [];
        }
    }

    private sealed class EaGameCandidate
    {
        public string Name { get; set; } = "";
        public string AppId { get; set; } = null!;
        public string InstallLocation { get; set; } = null!;
    }
}