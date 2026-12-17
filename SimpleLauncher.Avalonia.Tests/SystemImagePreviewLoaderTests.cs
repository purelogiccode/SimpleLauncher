using Avalonia.Media.Imaging;
using Moq;
using Serilog.Core;
using Serilog.Events;
using SimpleLauncher.Avalonia.Services;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression tests for bugs 71143-71152: a corrupt/invalid system image file in
///     images/systems (for example an interrupted image-pack download) must not be logged
///     as an Error and reported to the bug-report API, and must fall back to the default image.
/// </summary>
public class SystemImagePreviewLoaderTests
{
    [Fact]
    public void TryLoad_CorruptImageFile_ReturnsNullAndLogsInformationNotError()
    {
        var folder = Directory.CreateTempSubdirectory("sl-preview-corrupt-");
        try
        {
            var imagePath = Path.Combine(folder.FullName, "Playstation 1.png");
            // Non-empty garbage stands in for a corrupt/half-written image; the decoder
            // throws the same ArgumentException Skia raises in the reported stack
            // ("Unable to load bitmap from provided data"). The headless test platform
            // does not run the Skia decoder, so inject the failing decoder explicitly.
            File.WriteAllBytes(imagePath, [0x01, 0x02, 0x03, 0x04, 0x05]);

            var sink = new CollectingSink();
            using var logger = new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .WriteTo.Sink(sink)
                .CreateLogger();

            var bitmap = SystemImagePreviewLoader.TryLoad(imagePath, logger, ThrowCorruptImage);

            Assert.Null(bitmap);
            Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
            Assert.Contains(sink.Events, static e =>
                e.Level == LogEventLevel.Information && e.Exception is ArgumentException);
        }
        finally
        {
            Directory.Delete(folder.FullName, true);
        }
    }

    [Fact]
    public void TryLoad_MissingImageFile_LogsInformationNotError()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"sl-preview-missing-{Guid.NewGuid():N}.png");
        var sink = new CollectingSink();
        using var logger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.Sink(sink)
            .CreateLogger();

        var bitmap = SystemImagePreviewLoader.TryLoad(missingPath, logger);

        Assert.Null(bitmap);
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        Assert.Contains(sink.Events, static e =>
            e.Level == LogEventLevel.Information && e.Exception is FileNotFoundException or DirectoryNotFoundException);
    }

    [Fact]
    public void TryLoad_ValidImage_ReturnsDecodedBitmap()
    {
        var folder = Directory.CreateTempSubdirectory("sl-preview-valid-");
        try
        {
            var imagePath = Path.Combine(folder.FullName, "valid.png");
            // 1x1 transparent PNG.
            File.WriteAllBytes(imagePath, Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="));

            var logger = new Mock<ILogger>();
            var bitmap = HeadlessAvalonia.RunOnUiThread(() => SystemImagePreviewLoader.TryLoad(imagePath, logger.Object));

            Assert.NotNull(bitmap);
            using (bitmap)
            {
                Assert.True(bitmap.PixelSize.Width > 0);
                Assert.True(bitmap.PixelSize.Height > 0);
            }

            logger.VerifyNoOtherCalls();
        }
        finally
        {
            Directory.Delete(folder.FullName, true);
        }
    }

    private static Bitmap ThrowCorruptImage(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        throw new ArgumentException("Unable to load bitmap from provided data", nameof(stream));
    }

    private sealed class CollectingSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent)
        {
            Events.Add(logEvent);
        }
    }
}
