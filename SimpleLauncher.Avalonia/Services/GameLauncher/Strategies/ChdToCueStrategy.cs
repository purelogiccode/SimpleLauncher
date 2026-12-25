using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Lifecycle;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Services.GameLauncher.Strategies;

/// <summary>
///     Converts CHD files to CUE/BIN format for emulators that do not support CHD natively (e.g., 4DO, Raine).
///     COPY of the WPF ChdToCueStrategy — resource lookups replaced with English fallback strings,
///     IConfiguration moved to the constructor (no App.ServiceProvider dependency).
/// </summary>
internal class ChdToCueStrategy : ILaunchStrategy
{
    private readonly IConfiguration _configuration;
    private readonly IDiscConverter _discConverter;
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBox;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ChdToCueStrategy" /> class.
    /// </summary>
    public ChdToCueStrategy(IUserDialogService messageBox, ILogger logger, IDiscConverter discConverter,
        IConfiguration configuration)
    {
        _messageBox = messageBox;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _discConverter = discConverter;
        _configuration = configuration;
    }

    /// <inheritdoc />
    public int Priority => 25;

    /// <inheritdoc />
    public bool IsMatch(LaunchContext context)
    {
        if (string.IsNullOrEmpty(context.ResolvedFilePath) ||
            string.IsNullOrEmpty(context.EmulatorName))
        {
            return false;
        }

        var isChd = Path.GetExtension(context.ResolvedFilePath).Equals(".chd", StringComparison.OrdinalIgnoreCase);
        if (!isChd) return false;

        var is4Do = context.EmulatorName.Contains("4do", StringComparison.OrdinalIgnoreCase) ||
                    (context.EmulatorManager?.EmulatorLocation?.Contains("4do.exe",
                        StringComparison.OrdinalIgnoreCase) ?? false);

        var isRaine = context.EmulatorName.Contains("Raine", StringComparison.OrdinalIgnoreCase) ||
                      (context.EmulatorManager?.EmulatorLocation?.Contains("raine",
                          StringComparison.OrdinalIgnoreCase) ?? false);

        return is4Do || isRaine;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(LaunchContext context, ILauncherService launcher)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        const string convertingMsg = "Converting CHD...";

        context.LoadingState?.SetLoadingState(true, convertingMsg);

        string? cuePath;
        try
        {
            cuePath = await _discConverter.ConvertChdToCueBinAsync(context.ResolvedFilePath,
                context.CancellationToken);
        }
        finally
        {
            // Always end conversion loading state before launching
            context.LoadingState?.SetLoadingState(false);
        }

        if (cuePath == null)
        {
            await _messageBox.ThereWasAnErrorLaunchingThisGameAsync(
                PathHelper.ResolveLogFilePath(_configuration), _logger);
            return;
        }

        await using var session = new LaunchSession(_logger);
        session.AddResource("CHD conversion output", () => CleanupConvertedFiles(cuePath));

        await launcher.LaunchRegularEmulatorAsync(cuePath, context.EmulatorName, context.SystemManagerService!,
            context.EmulatorManager!, context.Parameters, context.WindowContext!, context.LoadingState,
            cancellationToken: context.CancellationToken);
    }

    /// <summary>
    ///     Deletes the temporary files produced by a CHD conversion. Multi-track and
    ///     GD-ROM conversions produce per-track .bin files besides the CUE/BIN pair, so
    ///     everything sharing the conversion's unique base name is removed.
    /// </summary>
    internal void CleanupConvertedFiles(string convertedPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(convertedPath);
            if (string.IsNullOrEmpty(directory))
            {
                if (File.Exists(convertedPath)) File.Delete(convertedPath);
                _logger.Debug($"Cleaned up temporary CHD conversion files: {convertedPath}");
                return;
            }

            var baseName = Path.GetFileNameWithoutExtension(convertedPath);
            foreach (var file in Directory.EnumerateFiles(directory, baseName + "*"))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex)
                {
                    _logger.Debug($"Failed to delete temporary CHD file '{file}': {ex.Message}");
                }
            }

            _logger.Debug($"Cleaned up temporary CHD conversion files: {convertedPath}");
        }
        catch (Exception ex)
        {
            _logger.Debug($"Failed to cleanup CHD temp files: {ex.Message}");
        }
    }
}
