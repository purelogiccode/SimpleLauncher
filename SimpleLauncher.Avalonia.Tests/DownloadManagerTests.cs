using System.Net;
using Moq;
using SimpleLauncher.Avalonia.Services.AvaloniaServices;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.DownloadService;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests for the DownloadManager install step: archive downloads go through the
///     extraction service, while single-file emulator downloads (Linux .AppImage/.run/.sh)
///     are installed directly into the destination folder (bug #67537).
/// </summary>
public class DownloadManagerTests
{
    private static DownloadManager CreateManager(byte[] payload, out Mock<IExtractionService> extraction)
    {
        HeadlessAvalonia.EnsureInitialized();

        var httpClient = TestDependencies.HttpClientWith(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        });

        extraction = new Mock<IExtractionService>();
        return new DownloadManager(
            TestDependencies.HttpFactory(httpClient).Object,
            extraction.Object,
            TestDependencies.Logger().Object,
            TestDependencies.ResourceProvider().Object,
            new AvaloniaDispatcherService());
    }

    private static DownloadManager CreateStreamingManager(Func<HttpContent> contentFactory,
        out Mock<ILogger> logger)
    {
        HeadlessAvalonia.EnsureInitialized();

        var httpClient = TestDependencies.HttpClientWith(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = contentFactory()
        });

        logger = TestDependencies.Logger();
        return new DownloadManager(
            TestDependencies.HttpFactory(httpClient).Object,
            new Mock<IExtractionService>().Object,
            logger.Object,
            TestDependencies.ResourceProvider().Object,
            new AvaloniaDispatcherService());
    }

    private static void DeleteTempDownload(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // best-effort cleanup
        }
    }

    [Theory]
    [InlineData("azahar.AppImage", true)]
    [InlineData("duckstation.run", true)]
    [InlineData("retroarch.sh", true)]
    [InlineData("emulator.zip", false)]
    [InlineData("dosbox-staging-linux-x86_64-v0.83.0.tar.xz", false)]
    [InlineData("retroarch", false)]
    public void IsSingleFileExecutableDownload_ClassifiesDownloadedFiles(string fileName, bool expected)
    {
        Assert.Equal(expected, DownloadManager.IsSingleFileExecutableDownload(fileName));
    }

    [Fact]
    public async Task ExtractFileAsync_InstallsAppImageDirectlyAndSetsExecuteBits()
    {
        var payload = "fake appimage bytes"u8.ToArray();
        using var manager = CreateManager(payload, out var extraction);
        var destination = Directory.CreateTempSubdirectory("sl-appimage-install-");
        string? downloaded = null;
        try
        {
            downloaded = await manager.DownloadFileAsync("https://example.com/azahar.AppImage");
            Assert.NotNull(downloaded);

            var result = await manager.ExtractFileAsync(downloaded, destination.FullName);

            Assert.True(result);

            // The extraction service must not be asked to unpack a non-archive (bug #67537).
            extraction.Verify(e => e.ExtractToFolderAsync(It.IsAny<string>(), It.IsAny<string>()), Times.Never);

            var installed = Path.Combine(destination.FullName, "azahar.AppImage");
            Assert.True(File.Exists(installed));
            Assert.Equal(payload, await File.ReadAllBytesAsync(installed));

            if (!OperatingSystem.IsWindows())
            {
                // AppImages are launched directly, so the install must add the execute bits.
                var mode = File.GetUnixFileMode(installed);
                Assert.True(mode.HasFlag(UnixFileMode.UserExecute));
                Assert.True(mode.HasFlag(UnixFileMode.GroupExecute));
                Assert.True(mode.HasFlag(UnixFileMode.OtherExecute));
            }
        }
        finally
        {
            DeleteTempDownload(downloaded);
            destination.Delete(true);
        }
    }

    [Fact]
    public async Task ExtractFileAsync_ExtractsArchiveDownloads()
    {
        var payload = "fake zip bytes"u8.ToArray();
        using var manager = CreateManager(payload, out var extraction);
        var destination = Directory.CreateTempSubdirectory("sl-archive-extract-");
        string? downloaded = null;
        try
        {
            downloaded = await manager.DownloadFileAsync("https://example.com/emulator.zip");
            Assert.NotNull(downloaded);

            extraction.Setup(e => e.ExtractToFolderAsync(downloaded, destination.FullName)).ReturnsAsync(true);

            var result = await manager.ExtractFileAsync(downloaded, destination.FullName);

            Assert.True(result);
            extraction.Verify(e => e.ExtractToFolderAsync(downloaded, destination.FullName), Times.Once);
        }
        finally
        {
            DeleteTempDownload(downloaded);
            destination.Delete(true);
        }
    }

    [Fact]
    public async Task ExtractFileAsync_UnsupportedArchiveContainerIsNotInstalledDirectly()
    {
        var payload = "fake tar.xz bytes"u8.ToArray();
        using var manager = CreateManager(payload, out var extraction);
        var destination = Directory.CreateTempSubdirectory("sl-tar-extract-");
        string? downloaded = null;
        try
        {
            downloaded = await manager.DownloadFileAsync(
                "https://example.com/dosbox-staging-linux-x86_64-v0.83.0.tar.xz");
            Assert.NotNull(downloaded);

            extraction.Setup(e => e.ExtractToFolderAsync(downloaded, destination.FullName)).ReturnsAsync(false);

            var result = await manager.ExtractFileAsync(downloaded, destination.FullName);

            Assert.False(result);

            // Compressed TAR wrappers are archives (even though extraction does not support
            // them yet): they must never be copied into the emulator folder as-is.
            extraction.Verify(e => e.ExtractToFolderAsync(downloaded, destination.FullName), Times.Once);
            Assert.False(File.Exists(Path.Combine(destination.FullName,
                "dosbox-staging-linux-x86_64-v0.83.0.tar.xz")));
        }
        finally
        {
            DeleteTempDownload(downloaded);
            destination.Delete(true);
        }
    }

    [Fact]
    public async Task DownloadFileAsync_UserCancelDeletesThePartialFile()
    {
        var stream = new StallingStream(prefixBytes: 4096);
        using var manager = CreateStreamingManager(() => new RawStreamContent(stream), out _);
        var tempFile = Path.Combine(manager.TempFolder, "cancel-me.zip");
        try
        {
            var download = manager.DownloadFileAsync("https://example.com/cancel-me.zip");
            await stream.WaitUntilStalledAsync();
            Assert.True(File.Exists(tempFile), "the download should have written a partial file");

            manager.CancelDownload();
            var result = await download;

            Assert.Null(result);
            Assert.False(File.Exists(tempFile), "a user cancel must remove the partial download (BUG-07)");
        }
        finally
        {
            DeleteTempDownload(tempFile);
        }
    }

    [Fact]
    public async Task DownloadFileAsync_StalledBodyFailsAfterRetriesAndCleansUp()
    {
        using var manager = CreateStreamingManager(
            () => new RawStreamContent(new StallingStream(prefixBytes: 4096)), out var logger);
        manager.StallTimeout = TimeSpan.FromMilliseconds(150);
        var tempFile = Path.Combine(manager.TempFolder, "stalled.zip");
        try
        {
            var result = await manager.DownloadFileAsync("https://example.com/stalled.zip");

            Assert.Null(result);
            Assert.False(File.Exists(tempFile), "a stalled download must clean up its partial file (BUG-08)");

            // The stall is reported as an IOException that keeps the canceled read as its
            // InnerException, so the failure log preserves the original cause. (Serilog 4.x
            // exposes Information as a default interface method, which Moq intercepts directly.)
            logger.Verify(l => l.Information(
                    It.Is<Exception>(ex => ex is IOException
                                           && ex.InnerException is OperationCanceledException),
                    It.IsAny<string>()),
                Times.AtLeastOnce);
        }
        finally
        {
            DeleteTempDownload(tempFile);
        }
    }

    [Fact]
    public async Task DownloadFileAsync_TruncatedBodyFailsAfterRetriesAndCleansUp()
    {
        using var manager = CreateStreamingManager(
            () => new TruncatedContent(new byte[128], declaredLength: 4096), out _);
        var tempFile = Path.Combine(manager.TempFolder, "truncated.zip");
        try
        {
            var result = await manager.DownloadFileAsync("https://example.com/truncated.zip");

            Assert.Null(result);
            Assert.False(File.Exists(tempFile),
                "a response shorter than Content-Length must not leave the partial file behind");
        }
        finally
        {
            DeleteTempDownload(tempFile);
        }
    }

    [Fact]
    public void CheckAvailableDiskSpace_UncTempFolder_DoesNotFailTheDownload()
    {
        // DriveInfo rejects UNC roots, which used to make every download fail with
        // "Cannot check disk space" when %TEMP% points at a file share. The check is
        // advisory, so a UNC path must be treated as "enough space" instead of fatal.
        if (!OperatingSystem.IsWindows()) return;

        var method = typeof(DownloadManager).GetMethod("CheckAvailableDiskSpace",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);

        var result = (bool?)method.Invoke(null, [@"\\server\share\temp", 0L]);

        Assert.True(result);
    }

    /// <summary>
    ///     Emits a fixed prefix and then blocks until the read is canceled, simulating a
    ///     connection that dies while the response body is still streaming.
    /// </summary>
    private sealed class StallingStream(int prefixBytes) : Stream
    {
        private readonly TaskCompletionSource _stalled =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _position;
        private readonly int _prefixBytes = prefixBytes;

        public Task WaitUntilStalledAsync()
        {
            return _stalled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            if (_position < _prefixBytes)
            {
                var count = Math.Min(buffer.Length, _prefixBytes - _position);
                buffer.Span[..count].Fill(0x41);
                _position += count;
                return count;
            }

            _stalled.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }

    [Theory]
    [InlineData("RetroArch_Metal.dmg", true)]
    [InlineData("RETROARCH.DMG", true)]
    [InlineData("emulator.zip", false)]
    [InlineData("emulator.AppImage", false)]
    [InlineData("emulator", false)]
    public void IsDiskImageDownload_DetectsMacDiskImages(string fileName, bool expected)
    {
        Assert.Equal(expected, DownloadManager.IsDiskImageDownload(fileName));
    }

    [Fact]
    public async Task ExtractFileAsync_MacDiskImage_InstallsAppBundleAndRestoresExecuteBit()
    {
        if (!OperatingSystem.IsMacOS()) return;

        var workDirectory = Path.Combine(Path.GetTempPath(), "SimpleLauncherDmgTests", Guid.NewGuid().ToString("N"));
        var stagingDirectory = Path.Combine(workDirectory, "staging");
        var appBundle = Path.Combine(stagingDirectory, "Dummy.app");
        var macOsDirectory = Path.Combine(appBundle, "Contents", "MacOS");
        var executable = Path.Combine(macOsDirectory, "Dummy");
        Directory.CreateDirectory(macOsDirectory);
        await File.WriteAllTextAsync(Path.Combine(appBundle, "Contents", "Info.plist"),
            """<?xml version="1.0" encoding="UTF-8"?><plist version="1.0"><dict><key>CFBundleExecutable</key><string>Dummy</string></dict></plist>""");
        await File.WriteAllTextAsync(executable, "#!/bin/sh\nexit 0\n");
        File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        var dmgPath = Path.Combine(workDirectory, "Dummy.dmg");
        var create = await RunProcessAsync("hdiutil",
        [
            "create", "-quiet", "-volname", "Dummy", "-srcfolder", stagingDirectory, "-ov", "-format", "UDZO", dmgPath
        ]);
        Assert.Equal(0, create.ExitCode);

        var destination = Path.Combine(workDirectory, "installed");
        var manager = CreateManager([], out _);
        var installed = await manager.ExtractFileAsync(dmgPath, destination);

        Assert.True(installed);
        var installedExecutable = Path.Combine(destination, "Dummy.app", "Contents", "MacOS", "Dummy");
        Assert.True(File.Exists(installedExecutable));
        Assert.True((File.GetUnixFileMode(installedExecutable) & UnixFileMode.UserExecute) != UnixFileMode.None);

        var quarantine = await RunProcessAsync("xattr", ["-p", "com.apple.quarantine", Path.Combine(destination, "Dummy.app")]);
        Assert.NotEqual(0, quarantine.ExitCode);

        Directory.Delete(workDirectory, true);
    }

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunProcessAsync(
        string fileName, IReadOnlyList<string> arguments)
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(startInfo)!;
        var standardOutput = await process.StandardOutput.ReadToEndAsync();
        var standardError = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, standardOutput, standardError);
    }

    /// <summary>
    ///     Delivers fewer bytes than the declared Content-Length and then ends cleanly,
    ///     like a proxy/CDN that truncates a response without an error.
    /// </summary>
    private sealed class TruncatedContent : HttpContent
    {
        private readonly byte[] _payload;
        private readonly long _declaredLength;

        public TruncatedContent(byte[] payload, long declaredLength)
        {
            _payload = payload;
            _declaredLength = declaredLength;
            Headers.ContentLength = declaredLength;
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            return Task.FromResult<Stream>(new MemoryStream(_payload, writable: false));
        }

        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context)
        {
            return target.WriteAsync(_payload).AsTask();
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _declaredLength;
            return true;
        }
    }

    private sealed class RawStreamContent(Stream stream) : HttpContent
    {
        private readonly Stream _stream = stream;

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            return Task.FromResult(_stream);
        }

        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context)
        {
            return Task.CompletedTask;
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}