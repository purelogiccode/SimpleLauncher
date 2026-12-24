using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;

namespace SimpleLauncher.Avalonia.Services.GameLauncher;

/// <summary>
///     Result of emulator pre-flight validation: whether the launch may proceed and the
///     emulator-family flags later needed to build arguments.
/// </summary>
/// <param name="Allowed">True when the launch passed all pre-flight checks.</param>
/// <param name="IsMame">Whether the emulator is in the MAME family.</param>
/// <param name="IsRaine">Whether the emulator is Raine.</param>
internal sealed record EmulatorPreflightResult(bool Allowed, bool IsMame, bool IsRaine);

/// <summary>
///     Validates emulator input before launching: incompatible game formats and required
///     parameter flags, showing the user dialogs and AI-fix prompt on failure. Extracted from
///     <see cref="LauncherService.LaunchRegularEmulatorAsync" /> so the pre-flight rules are
///     testable without constructing the full launcher pipeline.
/// </summary>
internal sealed class EmulatorPreflightValidator
{
    private readonly AskAiToFixParameters _askAiToFixParameters;
    private readonly ILogger _logger;
    private readonly IMessageBoxLibraryService _messageBox;
    private readonly IExternalLinkService _externalLinks;

    public EmulatorPreflightValidator(
        IMessageBoxLibraryService messageBox,
        AskAiToFixParameters askAiToFixParameters,
        ILogger logger,
        IExternalLinkService externalLinks)
    {
        _messageBox = messageBox;
        _askAiToFixParameters = askAiToFixParameters;
        _logger = logger;
        _externalLinks = externalLinks;
    }

    /// <summary>
    ///     Runs the emulator-specific input checks against the post-mount/extraction target.
    ///     Returns a blocked result after showing the corresponding dialog/AI-fix prompt.
    /// </summary>
    internal async Task<EmulatorPreflightResult> ValidateAsync(
        ISystemManager selectedSystemManager,
        Emulator selectedEmulatorManager,
        string emulatorName,
        string emulatorLocation,
        string actualFilePath,
        string launchParameters,
        ILoadingState? loadingStateProvider)
    {
        var actualExtension = Path.GetExtension(actualFilePath).ToLowerInvariant();
        var isOotakeEmulator = emulatorName.Contains("Ootake", StringComparison.OrdinalIgnoreCase) ||
                               emulatorLocation.Contains("ootake.exe", StringComparison.OrdinalIgnoreCase);
        if (isOotakeEmulator && actualExtension is ".chd" or ".bin" or ".cue" or ".iso")
        {
            _logger.Information(
                "Ootake does not support CHD/ISO/CUE-BIN image files. Launch blocked. File: {Path}",
                actualFilePath);
            await _messageBox.ShowAsync(UserDialogRequest.Error("OotakeemulatordoesnotsupportCHD", "Error"));
            return new EmulatorPreflightResult(false, false, false);
        }

        var isGeolithCore = (selectedEmulatorManager.EmulatorParameters ?? "")
            .Contains("geolith_libretro", StringComparison.OrdinalIgnoreCase);
        if (isGeolithCore && actualExtension is ".zip" or ".7z" or ".rar")
        {
            _logger.Information(
                "The Geolith libretro core only supports NEO files. Launch blocked. File: {Path}",
                actualFilePath);
            await _messageBox.GeolithCompressedFilesWarningAsync(_externalLinks, _logger);
            return new EmulatorPreflightResult(false, false, false);
        }

        // Emulator pre-flight checks (from the original launcher)
        // (Config handlers already ran in HandleButtonClickAsync, before strategy
        // dispatch - WPF parity. Parameters may have been modified there; they flow
        // here via rawEmulatorParameters.)
        var emulatorPath = selectedEmulatorManager.EmulatorLocation ?? "";
        var isRetroArch = Matches(emulatorName, emulatorPath, "RetroArch");
        var isMame = PathHelper.IsMameFamilyEmulator(emulatorName, emulatorPath);
        var isRaine = emulatorName.Contains("Raine", StringComparison.OrdinalIgnoreCase);
        var isXemu = Matches(emulatorName, emulatorPath, "Xemu");

        if (isRetroArch && !PathHelper.ContainsStandaloneFlag(launchParameters, "-L"))
        {
            _logger.Debug(
                "[LaunchRegularEmulatorAsync] RetroArch parameter should contain -L. Parameter field: {Parameters}",
                launchParameters);
            _logger.Information(
                "[LaunchRegularEmulatorAsync] RetroArch parameter should contain -L. Parameter field: {Parameters}",
                launchParameters);
            await _messageBox.ShowAsync(UserDialogRequest.Compose(
                "RetroArch parameters must contain \"-L\" pointing to the desired core.\n\n" +
                "Example: -L \"cores\\snes9x_libretro.dll\"",
                "RetroArch Parameter Issue", MessageBoxButton.Ok, MessageBoxImage.Error));
            await _askAiToFixParameters.ExecuteAsync(
                selectedSystemManager, selectedEmulatorManager, loadingStateProvider);
            return new EmulatorPreflightResult(false, isMame, isRaine);
        }

        // WPF parity: block when isXemu and parameters don't contain -dvd_path for ANY file
        if (isXemu && !launchParameters.Contains("-dvd_path", StringComparison.OrdinalIgnoreCase))
        {
            _logger.Debug(
                "[LaunchRegularEmulatorAsync] Xemu parameter should contain '-dvd_path'. Parameter field: {Parameters}",
                launchParameters);
            _logger.Information(
                "[LaunchRegularEmulatorAsync] Xemu parameter should contain '-dvd_path'. Parameter field: {Parameters}",
                launchParameters);
            await _messageBox.ShowAsync(UserDialogRequest.Compose(
                "Xemu parameters must contain \"-dvd_path\" pointing to the disc image.\n\n" +
                "Example: -dvd_path \"%ROM%\"",
                "Xemu Parameter Issue", MessageBoxButton.Ok, MessageBoxImage.Error));
            await _askAiToFixParameters.ExecuteAsync(
                selectedSystemManager, selectedEmulatorManager, loadingStateProvider);
            return new EmulatorPreflightResult(false, isMame, isRaine);
        }

        return new EmulatorPreflightResult(true, isMame, isRaine);
    }

    private static bool Matches(string emulatorName, string emulatorLocation, params string[] keywords)
    {
        return keywords.Any(keyword =>
            emulatorName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
            emulatorLocation.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }
}
