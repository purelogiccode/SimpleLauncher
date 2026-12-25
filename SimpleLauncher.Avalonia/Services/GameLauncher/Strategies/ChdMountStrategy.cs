using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;
using SimpleLauncher.Core.Services.Lifecycle;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Avalonia.Services.GameLauncher.Strategies;

/// <summary>
///     Strategy for mounting CHD files and launching them with compatible emulators.
///     Direct COPY of the WPF ChdMountStrategy (namespace only).
/// </summary>
internal class ChdMountStrategy : ILaunchStrategy
{
    private readonly IConfiguration _configuration;
    private readonly IDiscConverter _discConverter;
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBox;
    private readonly IMountChdFiles _mountChdFiles;
    private readonly IMountXisoFiles _mountXisoFiles;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ChdMountStrategy" /> class with the specified dependencies.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="messageBox">The message box service for user notifications.</param>
    /// <param name="mountChdFiles">The CHD mounting service.</param>
    /// <param name="mountXisoFiles">The Xbox image mounting service (SimpleXisoDrive; Linux Xbox-ISO CHDs).</param>
    /// <param name="discConverter">The chdman-backed converter used on platforms without Dokan (Linux/macOS).</param>
    /// <param name="logger">The logger instance.</param>
    public ChdMountStrategy(IConfiguration configuration, IUserDialogService messageBox,
        IMountChdFiles mountChdFiles, IMountXisoFiles mountXisoFiles, IDiscConverter discConverter, ILogger logger)
    {
        _configuration = configuration;
        _messageBox = messageBox;
        _mountChdFiles = mountChdFiles;
        _mountXisoFiles = mountXisoFiles;
        _discConverter = discConverter;
        _logger = logger;
    }

    /// <inheritdoc />
    public int Priority => 10;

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

        var isRetroArch = context.EmulatorName.Contains("RetroArch", StringComparison.OrdinalIgnoreCase) ||
                          (context.EmulatorManager?.EmulatorLocation?.Contains("retroarch.exe",
                              StringComparison.OrdinalIgnoreCase) ?? false);
        if (isRetroArch) return false; // we do not mount chd if emulator is RetroArch

        if (DosBoxLaunchStrategy.IsDosBoxEmulator(context))
            return false; // let DosBoxLaunchStrategy handle CHD for DOSBox

        var flags = ResolveEmulatorFlags(context);
        return flags.IsAny;
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(LaunchContext context, ILauncherService launcher)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var flags = ResolveEmulatorFlags(context);

        var logPath = PathHelper.ResolveLogFilePath(_configuration);

        // Xbox emulators: Xbox ISO CHDs mount directly through the bundled SimpleXisoDrive
        // build (on-demand hunk decompression; no conversion temp files) on Windows and
        // Linux: xemu gets the virtual image.iso, Cxbx-Reloaded the mounted default.xbe.
        // When the platform mount backend is unavailable or the mount fails, the
        // CHDMounter/conversion paths below take over.
        if ((flags.IsXemu || flags.IsCxbxReloaded) && _mountXisoFiles.IsMountBackendAvailable)
        {
            await using var mountedXiso = flags.IsXemu
                ? await _mountXisoFiles.MountImageIsoAsync(context.ResolvedFilePath, _logger, _messageBox,
                    context.CancellationToken)
                : await _mountXisoFiles.MountAsync(context.ResolvedFilePath, _logger, _messageBox,
                    context.CancellationToken);

            if (mountedXiso.IsMounted)
            {
                await launcher.LaunchRegularEmulatorAsync(mountedXiso.MountedPath, context.EmulatorName,
                    context.SystemManagerService!, context.EmulatorManager!, context.Parameters,
                    context.WindowContext!, context.LoadingState, context.ResolvedFilePath,
                    context.CancellationToken);
                return;
            }

            _logger.Debug(
                "[ChdMountStrategy] SimpleXisoDrive could not mount the CHD; falling back to CHDMounter/conversion.");
        }

        // Get the console alias for CHDMounter based on system and emulator
        var consoleAlias = _mountChdFiles.GetConsoleAliasFromSystemName(context.SystemName, context.EmulatorName,
            context.EmulatorManager?.EmulatorLocation, _logger);

        // Windows mounts through Dokan/WinFsp, Linux through FUSE 3. On Linux the managed CHDSharp
        // conversion is the fallback when FUSE or the CHDMounter runtime is unavailable.
        await using var mountedDrive =
            await _mountChdFiles.MountAsync(context.ResolvedFilePath, consoleAlias, _logger, _messageBox,
                context.CancellationToken);

        if (mountedDrive.IsMounted)
        {
            var gameFilePath = FindGameFileForEmulator(mountedDrive.MountedPath, flags);

            if (string.IsNullOrEmpty(gameFilePath))
            {
                _logger.Debug(
                    $"[ChdMountStrategy] No suitable game file found in mounted CHD at {mountedDrive.MountedPath}");
                // Expected condition (unsupported input; user already gets UI feedback): not a bug,
                // keep it out of the bug report service.
                _logger.Information($"No game file found in mounted CHD for emulator '{context.EmulatorName}'");
                await _messageBox.ThereWasAnErrorLaunchingThisGameAsync(logPath, _logger);
                return; // no launch strategy runs after this one
            }

            // Launch the emulator with the found game file
            // Pass the original CHD file path for display in notifications
            await launcher.LaunchRegularEmulatorAsync(
                gameFilePath,
                context.EmulatorName,
                context.SystemManagerService!,
                context.EmulatorManager!,
                context.Parameters,
                context.WindowContext!,
                context.LoadingState,
                context.ResolvedFilePath,
                context.CancellationToken);
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            // Mount failed - error message already shown by MountChdFiles
            return;
        }

        // Linux/macOS: no CHDMounter/FUSE mount available - convert the image with the managed
        // CHDSharp decoder and launch the emulator on the converted file.
        await ExecuteWithChdmanConversionAsync(context, launcher, flags);
    }

    /// <summary>
    ///     Finds the emulator-specific launch file inside a mounted CHD (EBOOT.BIN, default.xex,
    ///     image.iso, default.xbe, a .bin or a .cue file).
    /// </summary>
    private string? FindGameFileForEmulator(string mountedPath, EmulatorFlags flags)
    {
        if (flags.IsRpcs3)
        {
            // RPCS3 needs the path to EBOOT.BIN
            return FindEbootBin.FindEbootBinRecursive(mountedPath, _logger, _logger);
        }

        if (flags.IsXenia)
        {
            // Xenia needs the path to default.xex
            return FindDefaultXex.Find(mountedPath, _logger);
        }

        if (flags.IsXemu)
        {
            // Xemu needs the path to image.iso
            return FindImageIso.Find(mountedPath, _logger);
        }

        if (flags.IsCxbxReloaded)
        {
            // Cxbx-Reloaded needs the path to default.xbe
            return FindDefaultXbe.Find(mountedPath, _logger);
        }

        if (flags.IsGens || flags.IsCdiEmu || flags.IsKegaFusion)
        {
            // Path to a .bin file
            return FindBinFile.Find(mountedPath, _logger);
        }

        if (flags.IsGenesisPlusGx || flags.Is4Do || flags.IsBlastem || flags.IsFinalBurnAlpha ||
            flags.IsFinalBurnNeo || flags.IsMednafen || flags.IsMesen || flags.IsNebula || flags.IsPcsxRedux ||
            flags.IsPicoDrive || flags.IsRaine || flags.IsTsugaru || flags.IsYabause)
        {
            // Path to a .cue file
            return FindCueFile.Find(mountedPath, _logger);
        }

        return null; // no emulator-specific file finder applies
    }

    /// <summary>
    ///     Linux/macOS fallback for CHD images: converts the image with chdman (CUE/BIN for
    ///     disc-based emulators, ISO for the emulators that expect a single image), launches
    ///     the emulator on the converted file, and deletes the temporary files afterwards.
    /// </summary>
    private async Task ExecuteWithChdmanConversionAsync(LaunchContext context, ILauncherService launcher,
        EmulatorFlags flags)
    {
        // RPCS3 and the Xbox emulators want the disc contents/image rather than a CUE sheet;
        // chdman's extractdvd produces the ISO they can open directly.
        var needsIso = flags.IsRpcs3 || flags.IsXenia || flags.IsXemu || flags.IsCxbxReloaded;
        var convertingMsg = needsIso ? "Converting CHD to ISO..." : "Converting CHD...";

        context.LoadingState?.SetLoadingState(true, convertingMsg);

        string? convertedPath;
        try
        {
            convertedPath = needsIso
                ? await _discConverter.ConvertChdToIsoAsync(context.ResolvedFilePath, context.CancellationToken)
                : await _discConverter.ConvertChdToCueBinAsync(context.ResolvedFilePath, context.CancellationToken);
        }
        finally
        {
            context.LoadingState?.SetLoadingState(false);
        }

        if (convertedPath == null)
        {
            await _messageBox.ThereWasAnErrorLaunchingThisGameAsync(
                PathHelper.ResolveLogFilePath(_configuration), _logger);
            return;
        }

        await using var session = new LaunchSession(_logger);
        session.AddResource("CHD conversion output", () => CleanupConvertedFiles(convertedPath));

        // Pass the original CHD path for display in notifications (WPF mount parity).
        await launcher.LaunchRegularEmulatorAsync(convertedPath, context.EmulatorName,
            context.SystemManagerService!, context.EmulatorManager!, context.Parameters,
            context.WindowContext!, context.LoadingState, context.ResolvedFilePath, context.CancellationToken);
    }

    /// <summary>
    ///     Deletes the temporary files produced by a chdman/CHDSharp conversion. Multi-track and
    ///     GD-ROM conversions produce per-track <c>.bin</c> files in addition to the CUE/BIN pair,
    ///     so everything sharing the conversion's unique base name is removed (LB-19).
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

    /// <summary>
    ///     Computes the emulator classification for one launch as an immutable value. Keeping the
    ///     flags local (instead of mutable instance fields) prevents concurrent launches on the
    ///     shared strategy instance from overwriting each other's emulator detection.
    /// </summary>
    private static EmulatorFlags ResolveEmulatorFlags(LaunchContext context)
    {
        var location = context.EmulatorManager?.EmulatorLocation;
        var name = context.EmulatorName;

        var is4Do = name.Contains("4do", StringComparison.OrdinalIgnoreCase) ||
                    (location?.Contains("4do.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isBlastem = name.Contains("blastem", StringComparison.OrdinalIgnoreCase) ||
                        (location?.Contains("blastem.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isCdiEmu = name.Contains("CDiEmu", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("CDi Emu", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("CDi-Emu", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("CDiEmulator", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("CDi Emulator", StringComparison.OrdinalIgnoreCase) ||
                       name.Contains("CDi-Emulator", StringComparison.OrdinalIgnoreCase) ||
                       (location?.Contains("wcdiemu", StringComparison.OrdinalIgnoreCase) ?? false);

        var isCxbxReloaded = name.Contains("Cxbx", StringComparison.OrdinalIgnoreCase) ||
                             (location?.Contains("cxbx", StringComparison.OrdinalIgnoreCase) ?? false);

        var isFinalBurnAlpha = name.Contains("FBAlpha", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("FB Alpha", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("FinalBurnAlpha", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("Final Burn Alpha", StringComparison.OrdinalIgnoreCase) ||
                               name.Contains("FinalBurn Alpha", StringComparison.OrdinalIgnoreCase) ||
                               (location?.Contains("fba64.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isFinalBurnNeo = name.Contains("FBNeo", StringComparison.OrdinalIgnoreCase) ||
                             name.Contains("FB Neo", StringComparison.OrdinalIgnoreCase) ||
                             name.Contains("FinalBurnNeo", StringComparison.OrdinalIgnoreCase) ||
                             name.Contains("Final Burn Neo", StringComparison.OrdinalIgnoreCase) ||
                             name.Contains("FinalBurn Neo", StringComparison.OrdinalIgnoreCase) ||
                             (location?.Contains("fbneo64.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isGenesisPlusGx = name.Contains("genesis plus gx", StringComparison.OrdinalIgnoreCase) ||
                              (location?.Contains("gen_sdl.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isGens = name.Contains("Gens", StringComparison.OrdinalIgnoreCase) ||
                     (location?.Contains("gens.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isKegaFusion = name.Contains("Kega Fusion", StringComparison.OrdinalIgnoreCase) ||
                           name.Contains("Fusion", StringComparison.OrdinalIgnoreCase) ||
                           (location?.Contains("fusion.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isMednafen = name.Contains("Mednafen", StringComparison.OrdinalIgnoreCase) ||
                         (location?.Contains("mednafen", StringComparison.OrdinalIgnoreCase) ?? false);

        var isMesen = name.Contains("Mesen", StringComparison.OrdinalIgnoreCase) ||
                      (location?.Contains("Mesen.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isNebula = name.Contains("Nebula", StringComparison.OrdinalIgnoreCase) ||
                       (location?.Contains("nebula.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isPcsxRedux = name.Contains("PCSX-Redux", StringComparison.OrdinalIgnoreCase) ||
                          name.Contains("PCSX Redux", StringComparison.OrdinalIgnoreCase) ||
                          (location?.Contains("pcsx-redux", StringComparison.OrdinalIgnoreCase) ?? false);

        var isPicoDrive = name.Contains("PicoDrive", StringComparison.OrdinalIgnoreCase) ||
                          name.Contains("Pico Drive", StringComparison.OrdinalIgnoreCase) ||
                          (location?.Contains("PicoDrive.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isRaine = name.Contains("raine", StringComparison.OrdinalIgnoreCase) ||
                      (location?.Contains("raine.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isRpcs3 = name.Contains("RPCS3", StringComparison.OrdinalIgnoreCase) ||
                      (location?.Contains("rpcs3", StringComparison.OrdinalIgnoreCase) ?? false);

        var isTsugaru = name.Contains("Tsugaru", StringComparison.OrdinalIgnoreCase) ||
                        (location?.Contains("Tsugaru_CUI.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        var isXemu = name.Contains("Xemu", StringComparison.OrdinalIgnoreCase) ||
                     (location?.Contains("xemu", StringComparison.OrdinalIgnoreCase) ?? false);

        var isXenia = name.Contains("Xenia", StringComparison.OrdinalIgnoreCase) ||
                      (location?.Contains("xenia", StringComparison.OrdinalIgnoreCase) ?? false);

        var isYabause = name.Contains("Yabause", StringComparison.OrdinalIgnoreCase) ||
                        (location?.Contains("yabause.exe", StringComparison.OrdinalIgnoreCase) ?? false);

        return new EmulatorFlags(is4Do, isBlastem, isCdiEmu, isCxbxReloaded, isFinalBurnAlpha,
            isFinalBurnNeo, isGenesisPlusGx, isGens, isKegaFusion, isMednafen, isMesen, isNebula, isPcsxRedux,
            isPicoDrive, isRaine, isRpcs3, isTsugaru, isXemu, isXenia, isYabause);
    }

    private readonly record struct EmulatorFlags(
        bool Is4Do, bool IsBlastem, bool IsCdiEmu, bool IsCxbxReloaded, bool IsFinalBurnAlpha,
        bool IsFinalBurnNeo, bool IsGenesisPlusGx, bool IsGens, bool IsKegaFusion, bool IsMednafen,
        bool IsMesen, bool IsNebula, bool IsPcsxRedux, bool IsPicoDrive, bool IsRaine, bool IsRpcs3,
        bool IsTsugaru, bool IsXemu, bool IsXenia, bool IsYabause)
    {
        public bool IsAny =>
            IsGenesisPlusGx || Is4Do || IsBlastem || IsCdiEmu || IsCxbxReloaded || IsFinalBurnAlpha ||
            IsFinalBurnNeo || IsGens || IsKegaFusion || IsMednafen || IsMesen || IsNebula || IsPcsxRedux ||
            IsPicoDrive || IsRaine || IsRpcs3 || IsTsugaru || IsXemu || IsXenia || IsYabause;
    }
}
