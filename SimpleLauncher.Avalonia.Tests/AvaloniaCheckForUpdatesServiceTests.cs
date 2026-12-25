using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Moq;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Core.Interfaces;
using CoreMessageBoxResult = SimpleLauncher.Core.Models.MessageBoxResult;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for <see cref="AvaloniaCheckForUpdatesService" /> (Phase 3 service).
///     All HTTP traffic is served by a fake HttpMessageHandler, so no live endpoints are hit.
///     The updater launch flow is exercised against an isolated temp directory — the real
///     updater shipped in the application output is never launched.
/// </summary>
public class AvaloniaCheckForUpdatesServiceTests : IDisposable
{
    private readonly string _updaterDir = Path.Combine(
        Path.GetTempPath(), "SimpleLauncherUpdateTests", Guid.NewGuid().ToString("N"));

    private static string Rid => AvaloniaCheckForUpdatesService.CurrentRuntimeIdentifier;

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_updaterDir)) Directory.Delete(_updaterDir, true);
        }
        catch
        {
            // Temp cleanup best-effort
        }
    }

    /// <summary>
    ///     Verifies the Avalonia app consumes the release bundle and the single Updater.exe
    ///     asset, and passes the canonical Windows executable name to the updater.
    /// </summary>
    [Fact]
    public void AssetNamesMatchTheReleaseBundle()
    {
        Assert.Equal($"release_9.9.9_{Rid}.zip",
            AvaloniaCheckForUpdatesService.ReleaseAssetName("9.9.9", Rid));
        Assert.Equal($"updater_{Rid}.zip", AvaloniaCheckForUpdatesService.UpdaterAssetName(Rid));
        Assert.Equal($"SimpleLauncher-9.9.9-{Rid}.AppImage",
            AvaloniaCheckForUpdatesService.AppImageAssetName("9.9.9", Rid));
        Assert.Equal(OperatingSystem.IsWindows() ? "Updater.exe" : "Updater",
            AvaloniaCheckForUpdatesService.UpdaterExecutableName);
        Assert.Equal(OperatingSystem.IsWindows() ? "SimpleLauncher.exe" : "SimpleLauncher.Avalonia",
            AvaloniaCheckForUpdatesService.AppExecutableName);
    }

    private static byte[] FakeAppImage()
    {
        // ELF magic + enough padding to pass the minimum-size guard.
        var bytes = new byte[1 * 1024 * 1024];
        bytes[0] = 0x7F;
        bytes[1] = (byte)'E';
        bytes[2] = (byte)'L';
        bytes[3] = (byte)'F';
        return bytes;
    }

    [Fact]
    public async Task DownloadAndReplaceAppImage_ReplacesTheRunningFile()
    {
        var target = Path.Combine(_updaterDir, "SimpleLauncher.AppImage");
        var (service, _, _) = CreateService(_ => Zip(FakeAppImage()));
        await File.WriteAllTextAsync(target, "old-appimage");

        var replaced = await service.DownloadAndReplaceAppImageAsync(
            "https://example.test/SimpleLauncher-9.9.9-linux-x64.AppImage", target);

        Assert.True(replaced);
        var actual = await File.ReadAllBytesAsync(target);
        Assert.True(FakeAppImage().SequenceEqual(actual));
        Assert.False(File.Exists(target + ".new"));
    }

    [Fact]
    public async Task DownloadAndReplaceAppImage_InvalidPayloadKeepsCurrentFile()
    {
        var target = Path.Combine(_updaterDir, "SimpleLauncher.AppImage");
        var (service, _, _) = CreateService(_ => Zip("<html>not an AppImage</html>"u8.ToArray()));
        await File.WriteAllTextAsync(target, "old-appimage");

        var replaced = await service.DownloadAndReplaceAppImageAsync(
            "https://example.test/SimpleLauncher-9.9.9-linux-x64.AppImage", target);

        Assert.False(replaced);
        Assert.Equal("old-appimage", await File.ReadAllTextAsync(target));
        Assert.False(File.Exists(target + ".new"));
    }

    [Fact]
    public async Task DownloadAndReplaceAppImage_FailureKeepsCurrentFile()
    {
        var target = Path.Combine(_updaterDir, "SimpleLauncher.AppImage");
        var (service, _, _) = CreateService(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        await File.WriteAllTextAsync(target, "old-appimage");

        var replaced = await service.DownloadAndReplaceAppImageAsync(
            "https://example.test/SimpleLauncher-9.9.9-linux-x64.AppImage", target);

        Assert.False(replaced);
        Assert.Equal("old-appimage", await File.ReadAllTextAsync(target));
        Assert.False(File.Exists(target + ".new"));
    }

    private static string GitHubReleaseJson(string versionTag, params string[] assetNames)
    {
        return JsonSerializer.Serialize(new
        {
            tag_name = versionTag,
            assets = assetNames.Select(n => new
            {
                name = n,
                browser_download_url =
                    $"https://github.com/purelogiccode/SimpleLauncher/releases/download/{versionTag}/{n}"
            })
        });
    }

    private static string LatestReleaseAssetsJson(string versionTag)
    {
        return GitHubReleaseJson(versionTag,
            AvaloniaCheckForUpdatesService.ReleaseAssetName(versionTag.TrimStart('v'), Rid),
            AvaloniaCheckForUpdatesService.UpdaterAssetName(Rid));
    }

    private (AvaloniaCheckForUpdatesService Service, Mock<IUserDialogService> MessageBox,
        Mock<IApplicationLifetime> Lifetime)
        CreateService(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var handler = new FakeMessageHandler(responder);
        var httpClient = new HttpClient(handler);

        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);

        var messageBox = new Mock<IUserDialogService>();
        var logger = new Mock<ILogger>();
        var lifetime = new Mock<IApplicationLifetime>();

        Directory.CreateDirectory(_updaterDir);
        var service = new AvaloniaCheckForUpdatesService(httpClientFactory.Object, messageBox.Object, logger.Object,
            lifetime.Object, _updaterDir, TestEnvironment.ConfigurationFromJson("{}"), new Mock<IExternalLinkService>().Object);
        return (service, messageBox, lifetime);
    }

    private static HttpResponseMessage Json(string content, int status = 200)
    {
        return new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json")
        };
    }

    private static HttpResponseMessage Text(string content, int status = 200)
    {
        return new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent(content, Encoding.UTF8, "text/plain")
        };
    }

    private static HttpResponseMessage Zip(byte[] bytes, int status = 200)
    {
        return new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new ByteArrayContent(bytes)
        };
    }

    private static byte[] CreateZip(params (string EntryName, byte[] Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            foreach (var (entryName, content) in entries)
            {
                var entry = archive.CreateEntry(entryName);
                using var stream = entry.Open();
                stream.Write(content);
            }
        }

        return ms.ToArray();
    }

    [Fact]
    public async Task ManualCheck_NewerVersionOnGitHub_UserAccepts_UpdaterDownloadFails_GuidesToManualDownload()
    {
        var (service, messageBox, lifetime) = CreateService(request =>
        {
            if (request.RequestUri!.Host.StartsWith("api.github.com", StringComparison.Ordinal))
                return Json(LatestReleaseAssetsJson("v9.9.9"));

            // Updater zip download fails
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("UpdaterLaunchFailed", StringComparison.Ordinal))), Times.Never);
        lifetime.Verify(m => m.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_NewerVersionOnGitHub_UserAccepts_UpdaterZipEmpty_GuidesToManualDownload()
    {
        var (service, messageBox, lifetime) = CreateService(request =>
        {
            if (request.RequestUri!.Host.StartsWith("api.github.com", StringComparison.Ordinal))
                return Json(LatestReleaseAssetsJson("v9.9.9"));

            return Zip(CreateZip(("dir/", [])));
        });

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Once);
        lifetime.Verify(m => m.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_UpdaterMissing_DownloadSucceeds_ExtractsAndAttemptsLaunch()
    {
        var (service, messageBox, lifetime) = CreateService(request =>
        {
            if (request.RequestUri!.Host.StartsWith("api.github.com", StringComparison.Ordinal))
                return Json(LatestReleaseAssetsJson("v9.9.9"));

            // A valid zip carrying a broken "updater" executable — extraction succeeds,
            // the launch attempt then fails (not a valid executable).
            return Zip(CreateZip(
                (AvaloniaCheckForUpdatesService.UpdaterExecutableName, "not an executable"u8.ToArray()),
                ("some-other-file.txt", "x"u8.ToArray())));
        });

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);

        await service.ManualCheckForUpdatesAsync(null);

        // The updater was extracted next to the (test) app directory
        Assert.True(File.Exists(Path.Combine(_updaterDir, AvaloniaCheckForUpdatesService.UpdaterExecutableName)));
        Assert.True(File.Exists(Path.Combine(_updaterDir, "some-other-file.txt")));

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("UpdaterLaunchFailed", StringComparison.Ordinal))), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Never);
        lifetime.Verify(m => m.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_UpdaterPresentButBroken_ShowsLaunchFailed()
    {
        var (service, messageBox, lifetime) = CreateService(_ =>
            Json(LatestReleaseAssetsJson("v9.9.9")));

        File.WriteAllText(Path.Combine(_updaterDir, AvaloniaCheckForUpdatesService.UpdaterExecutableName),
            "not an executable");

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("UpdaterLaunchFailed", StringComparison.Ordinal))), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Never);
        lifetime.Verify(m => m.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_UpdaterZipPathTraversal_AbortsExtractionAndShowsManual()
    {
        var (service, messageBox, lifetime) = CreateService(request =>
        {
            if (request.RequestUri!.Host.StartsWith("api.github.com", StringComparison.Ordinal))
                return Json(LatestReleaseAssetsJson("v9.9.9"));

            return Zip(CreateZip(("../evil.txt", "pwned"u8.ToArray())));
        });

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);

        await service.ManualCheckForUpdatesAsync(null);

        // The traversal entry must never be written outside the updater directory
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_updaterDir)!, "evil.txt")));
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Once);
        lifetime.Verify(m => m.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_UpdaterZipCaseVariantTraversal_AbortsOnUnix()
    {
        if (OperatingSystem.IsWindows()) return; // case-insensitive filesystem: the variant is the same folder

        // LB-17: on a case-sensitive filesystem a case-variant prefix ("/app/" vs "/APP/")
        // must not pass the containment test — OrdinalIgnoreCase used to accept it.
        var destinationName = Path.GetFileName(_updaterDir);
        var caseVariantEntry = $"../{destinationName.ToUpperInvariant()}/evil.txt";

        var (service, messageBox, lifetime) = CreateService(request =>
        {
            if (request.RequestUri!.Host.StartsWith("api.github.com", StringComparison.Ordinal))
                return Json(LatestReleaseAssetsJson("v9.9.9"));

            return Zip(CreateZip((caseVariantEntry, "pwned"u8.ToArray())));
        });

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);

        await service.ManualCheckForUpdatesAsync(null);

        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_updaterDir)!,
            destinationName.ToUpperInvariant(), "evil.txt")));
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Once);
        lifetime.Verify(m => m.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_UpdaterAssetMissingFromRelease_ShowsManual()
    {
        var (service, messageBox, lifetime) = CreateService(_ =>
            Json(GitHubReleaseJson("v9.9.9", AvaloniaCheckForUpdatesService.ReleaseAssetName("9.9.9", Rid))));

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Once);
        lifetime.Verify(m => m.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task SilentCheck_UpdaterAssetMissingFromRelease_GuidesToManualWithoutError()
    {
        var httpClient = new HttpClient(new FakeMessageHandler(_ =>
            Json(GitHubReleaseJson("v9.9.9", AvaloniaCheckForUpdatesService.ReleaseAssetName("9.9.9", Rid)))));
        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        var messageBox = new Mock<IUserDialogService>();
        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
                r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);
        var logger = new Mock<ILogger>();
        var lifetime = new Mock<IApplicationLifetime>();
        Directory.CreateDirectory(_updaterDir);
        var service = new AvaloniaCheckForUpdatesService(httpClientFactory.Object, messageBox.Object,
            logger.Object, lifetime.Object, _updaterDir, TestEnvironment.ConfigurationFromJson("{}"), new Mock<IExternalLinkService>().Object);

        await service.SilentCheckForUpdatesAsync();

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r =>
            r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("UpdaterLaunchFailed", StringComparison.Ordinal))), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<string>()), Times.Never);
        lifetime.Verify(l => l.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_NewerVersionOnGitHub_UserDeclines_NoUpdaterFlow()
    {
        var (service, messageBox, lifetime) = CreateService(_ =>
            Json(LatestReleaseAssetsJson("v9.9.9")));

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.No);

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Never);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("UpdaterLaunchFailed", StringComparison.Ordinal))), Times.Never);
        lifetime.Verify(m => m.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_CurrentVersionUpToDate_ShowsNoUpdateAvailable()
    {
        var (service, messageBox, _) = CreateService(_ =>
            Json(LatestReleaseAssetsJson("v5.6.1")));

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowAsync(It.IsAny<UserDialogRequest>()), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_GitHubUnavailable_FallsBackToSecondaryServer()
    {
        var (service, messageBox, _) = CreateService(request =>
        {
            var uri = request.RequestUri!;
            if (uri.Host.StartsWith("api.github.com", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.NotFound);

            if (uri.Host.StartsWith("assets.purelogiccode.com", StringComparison.Ordinal)) return Text("Version 9.9.9");

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))), Times.Once);
        messageBox.Verify(m => m.ShowAsync(UserDialogRequest.Error("Anerroroccurredwhilecheckingforupdates", "Error", additionalMessageKeys: new[] { "Theerrorwasreportedtothedeveloper" })), Times.Never);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("Therewasanerrorinstallingorupdating", StringComparison.Ordinal))), Times.Once); // updater zip is not a valid zip
    }

    [Fact]
    public async Task ManualCheck_GitHubThrows_FallsBackToSecondaryServer()
    {
        var (service, messageBox, _) = CreateService(request =>
        {
            var uri = request.RequestUri!;
            if (uri.Host.StartsWith("api.github.com", StringComparison.Ordinal))
                throw new HttpRequestException("network down");

            if (uri.Host.StartsWith("assets.purelogiccode.com", StringComparison.Ordinal)) return Text("Version 9.9.9");

            throw new InvalidOperationException("Unexpected request: " + uri);
        });

        messageBox.Setup(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))))
            .ReturnsAsync(CoreMessageBoxResult.Yes);

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("9.9.9.0", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public async Task SilentCheck_HttpTimeout_StaysSilentAndLogsNoError()
    {
        // Bug 68021: an HttpClient timeout during the silent check was logged as
        // an Error and filed as a bug report. A timeout is an expected
        // user-environment condition — the check must stay silent (no Error or
        // Warning, which is what reaches the bug-report sink) and show no UI.
        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(new ThrowingHandler(new TaskCanceledException(
                "The request was canceled due to the configured HttpClient.Timeout of 30 seconds elapsing.",
                new TimeoutException("The operation was canceled.")))));
        var messageBox = new Mock<IUserDialogService>();
        var logger = new Mock<ILogger>();
        var lifetime = new Mock<IApplicationLifetime>();

        Directory.CreateDirectory(_updaterDir);
        var service = new AvaloniaCheckForUpdatesService(httpClientFactory.Object, messageBox.Object, logger.Object,
            lifetime.Object, _updaterDir, TestEnvironment.ConfigurationFromJson("{}"), new Mock<IExternalLinkService>().Object);

        await service.SilentCheckForUpdatesAsync();

        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Warning(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        messageBox.Verify(m => m.ShowDialogAsync(It.IsAny<UserDialogRequest>()),
            Times.Never);
        messageBox.Verify(m => m.ShowAsync(UserDialogRequest.Error("Anerroroccurredwhilecheckingforupdates", "Error", additionalMessageKeys: new[] { "Theerrorwasreportedtothedeveloper" })), Times.Never);
        lifetime.Verify(m => m.Shutdown(), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_AllSourcesUnreachable_ShowsError()
    {
        var (service, messageBox, _) = CreateService(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound));

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowAsync(UserDialogRequest.Error("Anerroroccurredwhilecheckingforupdates", "Error", additionalMessageKeys: new[] { "Theerrorwasreportedtothedeveloper" })), Times.Once);
        messageBox.Verify(m => m.ShowDialogAsync(It.IsAny<UserDialogRequest>()), Times.Never);
    }

    [Fact]
    public async Task ManualCheck_InvalidVersionOnSecondaryServer_ShowsError()
    {
        var (service, messageBox, _) = CreateService(request =>
            request.RequestUri!.Host.StartsWith("api.github.com", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : Text("no version information here"));

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowAsync(UserDialogRequest.Error("Anerroroccurredwhilecheckingforupdates", "Error", additionalMessageKeys: new[] { "Theerrorwasreportedtothedeveloper" })), Times.Once);
    }

    [Fact]
    public async Task ManualCheck_GitHubResponseMissingVersion_ShowsError()
    {
        var (service, messageBox, _) = CreateService(_ =>
            Json("""{"message": "no tag_name here"}"""));

        await service.ManualCheckForUpdatesAsync(null);

        messageBox.Verify(m => m.ShowAsync(UserDialogRequest.Error("Anerroroccurredwhilecheckingforupdates", "Error", additionalMessageKeys: new[] { "Theerrorwasreportedtothedeveloper" })), Times.Once);
    }

    [Fact]
    public async Task ManualCheck_MalformedGitHubMetadata_IsLoggedAtInformationNotAsBug()
    {
        var httpClient = new HttpClient(new FakeMessageHandler(_ =>
            Text("<html>captive portal / rate limit page</html>")));
        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        var messageBox = new Mock<IUserDialogService>();
        var logger = new Mock<ILogger>();
        var lifetime = new Mock<IApplicationLifetime>();
        Directory.CreateDirectory(_updaterDir);

        var service = new AvaloniaCheckForUpdatesService(httpClientFactory.Object, messageBox.Object,
            logger.Object, lifetime.Object, _updaterDir, TestEnvironment.ConfigurationFromJson("{}"),
            new Mock<IExternalLinkService>().Object);

        await service.ManualCheckForUpdatesAsync(null);

        logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Error(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Warning(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Warning(It.IsAny<string>()), Times.Never);
        logger.Verify(l => l.Information(It.IsAny<Exception>(), It.IsAny<string>()), Times.AtLeastOnce);
    }

    private sealed class FakeMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

        public FakeMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(_responder(request));
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        private readonly Exception _exception;

        public ThrowingHandler(Exception exception)
        {
            _exception = exception;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromException<HttpResponseMessage>(_exception);
        }
    }
}
