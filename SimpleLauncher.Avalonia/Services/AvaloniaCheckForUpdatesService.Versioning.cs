using System.Text.Json;
using System.Text.RegularExpressions;
using SimpleLauncher.Core.Services;

namespace SimpleLauncher.Avalonia.Services;

internal partial class AvaloniaCheckForUpdatesService
{
    /// <summary>
    ///     Gets the latest release info from the GitHub API (trying each repository in order),
    ///     falling back to the secondary server (assets.purelogiccode.com) when GitHub is
    ///     unreachable.
    /// </summary>
    /// <returns>A tuple with the latest version, release package URL, updater zip URL, and whether the fallback was used.</returns>
    private async
        Task<(string? latestVersion, string? releasePackageUrl, string? updaterZipAssetUrl, bool fromFallback)>
        GetLatestReleaseInfoAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "request");

        foreach (var repoOwner in RepoOwners)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var response =
                    await _httpClient.GetAsync(
                        $"https://api.github.com/repos/{repoOwner}/{RepoName}/releases/latest", cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.Debug(
                        $"[UpdateChecker] GitHub API check for '{repoOwner}/{RepoName}' failed with status {response.StatusCode}; trying the next source.");
                    continue;
                }

                _logger.Debug("Check for Updates Success");

                var content = await response.Content.ReadAsStringAsync(cancellationToken);
                var (latestVersion, releasePackageUrl, updaterZipAssetUrl) =
                    ParseVersionAndAssetUrlsFromResponse(content);
                if (latestVersion is null)
                {
                    _logger.Debug(
                        $"[UpdateChecker] GitHub API response from '{repoOwner}/{RepoName}' could not be parsed; trying the next source.");
                    continue;
                }

                return (latestVersion, releasePackageUrl, updaterZipAssetUrl, false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Debug(
                    $"[UpdateChecker] GitHub API check for '{repoOwner}/{RepoName}' failed: {ex.Message}; trying the next source.");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Fallback: the secondary server hosts a version.txt file and the release packages.
        try
        {
            using var versionResponse =
                await _httpClient.GetAsync(SecondaryServerBaseUrl + "version.txt", cancellationToken);
            if (!versionResponse.IsSuccessStatusCode)
            {
                _logger.Debug(
                    $"[UpdateChecker] Secondary server check failed with status {versionResponse.StatusCode}.");
                return (null, null, null, false);
            }

            var versionText = (await versionResponse.Content.ReadAsStringAsync(cancellationToken)).Trim();
            var versionMatch = VersionRegex().Match(versionText);
            if (!versionMatch.Success)
            {
                _logger.Debug($"[UpdateChecker] Secondary server version.txt has no valid version: '{versionText}'.");
                return (null, null, null, false);
            }

            var rawVersion = versionMatch.Value;
            var latestVersion = NormalizeVersion(rawVersion);
            var releasePackageUrl = PackagingEnvironment.IsAppImage
                ? SecondaryServerBaseUrl + AppImageAssetName(rawVersion, CurrentRuntimeIdentifier)
                : SecondaryServerBaseUrl + ReleaseAssetName(rawVersion, CurrentRuntimeIdentifier);
            var updaterZipAssetUrl = PackagingEnvironment.IsAppImage
                ? null
                : SecondaryServerBaseUrl + UpdaterAssetName(CurrentRuntimeIdentifier);

            _logger.Information("GitHub API unavailable. Using the secondary server: version {LatestVersion}",
                latestVersion);
            return (latestVersion, releasePackageUrl, updaterZipAssetUrl, true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Debug($"[UpdateChecker] Secondary server check failed: {ex.Message}.");
            return (null, null, null, false);
        }
    }

    private bool IsNewVersionAvailable(string currentVersion, string latestVersion)
    {
        try
        {
            if (string.IsNullOrEmpty(currentVersion) || string.IsNullOrEmpty(latestVersion))
            {
                _logger.Error(
                    new ArgumentException("Current or latest version string is null or empty.", nameof(currentVersion)),
                    "Invalid version string for comparison");
                return false;
            }

            var currentNormalized = NonNumericRegex().Replace(currentVersion, "");
            var latestNormalized = NonNumericRegex().Replace(latestVersion, "");

            if (string.IsNullOrEmpty(currentNormalized) || string.IsNullOrEmpty(latestNormalized))
            {
                _logger.Error(
                    new ArgumentException("Normalized version string is null or empty after regex replace.",
                        nameof(latestVersion)), "Invalid version string after normalization");
                return false;
            }

            var current = new Version(currentNormalized);
            var latest = new Version(latestNormalized);
            return latest.CompareTo(current) > 0;
        }
        catch (ArgumentException ex)
        {
            if (currentVersion == null) return false;

            if (latestVersion != null)
            {
                _logger.Error(ex,
                    $"Invalid version number format after normalization. Current: '{currentVersion}', Latest: '{latestVersion}'.");
            }

            return false;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Unexpected error in IsNewVersionAvailable");
            return false;
        }
    }

    private (string? version, string? releasePackageUrl, string? updaterZipUrl) ParseVersionAndAssetUrlsFromResponse(
        string jsonResponse)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonResponse);
            var root = doc.RootElement;

            if (!root.TryGetProperty("tag_name", out var tagNameElement))
            {
                _logger.Information(new KeyNotFoundException("'tag_name' not found in GitHub API response."),
                    "GitHub API response did not contain a release tag; trying the next source");
                return (null, null, null);
            }

            var versionTag = tagNameElement.GetString();
            string? rawVersionStringFromTag = null;
            string? extractedNormalizedVersion = null;

            if (!string.IsNullOrEmpty(versionTag))
            {
                var versionMatch = VersionRegex().Match(versionTag);
                if (versionMatch.Success)
                {
                    rawVersionStringFromTag = versionMatch.Value;
                    extractedNormalizedVersion = NormalizeVersion(rawVersionStringFromTag);
                }
            }

            if (extractedNormalizedVersion == null)
            {
                _logger.Information(
                    new FormatException(
                        $"Could not extract or normalize a valid version from tag_name: '{versionTag}'."),
                    "GitHub API response had an invalid release tag; trying the next source");
                return (null, null, null);
            }

            string? foundReleasePackageUrl = null;
            string? foundUpdaterZipUrl = null;

            // An AppImage updates by replacing its outer file: it reads the AppImage asset
            // and has no use for the portable ZIP or the standalone Updater.
            var expectedUpdaterFileName = PackagingEnvironment.IsAppImage
                ? null
                : UpdaterAssetName(CurrentRuntimeIdentifier);
            var expectedReleaseFileName = PackagingEnvironment.IsAppImage
                ? AppImageAssetName(rawVersionStringFromTag!, CurrentRuntimeIdentifier)
                : ReleaseAssetName(rawVersionStringFromTag!, CurrentRuntimeIdentifier);

            _logger.Debug($"Searching for assets: '{expectedReleaseFileName}' and '{expectedUpdaterFileName}'");

            if (root.TryGetProperty("assets", out var assetsElement) && assetsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsElement.EnumerateArray())
                {
                    if (!asset.TryGetProperty("name", out var nameElement)) continue;

                    var assetName = nameElement.GetString();
                    if (expectedUpdaterFileName is not null &&
                        assetName?.Equals(expectedUpdaterFileName, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        if (asset.TryGetProperty("browser_download_url", out var downloadUrlElement))
                            foundUpdaterZipUrl = downloadUrlElement.GetString();
                    }
                    else if (assetName?.Equals(expectedReleaseFileName, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        if (asset.TryGetProperty("browser_download_url", out var downloadUrlElement))
                            foundReleasePackageUrl = downloadUrlElement.GetString();
                    }

                    if (foundReleasePackageUrl != null &&
                        (expectedUpdaterFileName is null || foundUpdaterZipUrl != null)) break;
                }

                if (expectedUpdaterFileName is not null && foundUpdaterZipUrl == null)
                {
                    // A release is not required to ship every platform: a missing asset means
                    // "no update for this platform", not an error (Error+ is reported as a bug).
                    _logger.Information(
                        $"GitHub API Asset Info: '{expectedUpdaterFileName}' asset not found in release '{versionTag}'; no updater for this platform in that release.");
                }

                if (foundReleasePackageUrl == null)
                {
                    // A release is not required to ship every platform: a missing asset means
                    // "no update for this platform", not an error (Error+ is reported as a bug).
                    _logger.Information(
                        $"GitHub API Asset Info: expected release package '{expectedReleaseFileName}' not found in release '{versionTag}'; no update package for this platform in that release.");
                }

                return (extractedNormalizedVersion, foundReleasePackageUrl, foundUpdaterZipUrl);
            }

            _logger.Information(new KeyNotFoundException("'assets' array not found or invalid in GitHub API response."),
                "GitHub API response did not contain a valid assets list; trying the next source");
        }
        catch (JsonException jsonEx)
        {
            // A proxy/captive-portal/HTML payload is an expected external condition, not a bug.
            _logger.Information(jsonEx, "GitHub API returned a non-JSON response; trying the next source");
        }
        catch (Exception ex)
        {
            _logger.Information(ex, "Could not parse the GitHub API release response; trying the next source");
        }

        return (null, null, null);
    }

    private static string NormalizeVersion(string? version)
    {
        if (string.IsNullOrEmpty(version)) return "0.0.0.0";

        var numericVersion = NonNumericRegex().Replace(version, "");
        numericVersion = MultiDotRegex().Replace(numericVersion, ".").Trim('.');
        if (string.IsNullOrEmpty(numericVersion)) return "0.0.0.0";

        var parts = new List<string>(numericVersion.Split('.', StringSplitOptions.RemoveEmptyEntries));

        while (parts.Count < 4) parts.Add("0");

        if (parts.Count > 4) parts = parts.GetRange(0, 4);

        return string.Join(".", parts);
    }

    [GeneratedRegex(@"[^\d\.]", RegexOptions.None, 1000)]
    private static partial Regex NonNumericRegex();

    [GeneratedRegex(@"(\d+(\.\d+){1,3})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture, 1000)]
    private static partial Regex VersionRegex();

    [GeneratedRegex(@"\.{2,}", RegexOptions.None, 1000)]
    private static partial Regex MultiDotRegex();
}