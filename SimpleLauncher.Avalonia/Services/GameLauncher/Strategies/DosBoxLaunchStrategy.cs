using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CleanAndDeleteFiles;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;
using SimpleLauncher.Core.Services.Lifecycle;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
using SimpleLauncher.Core.Services.Dialogs;
using SimpleLauncher.Core.Services.PlatformServices;

namespace SimpleLauncher.Avalonia.Services.GameLauncher.Strategies;

/// <summary>
///     Handles launching DOS games through DOSBox, including extraction of archives, ISO/CHD mounting,
///     and automatic .conf file generation for game executables.
///     COPY of the WPF DosBoxLaunchStrategy — the file-selection dialog is shown with the Avalonia
///     async ShowDialog API (owner window from IWindowContext); the .conf generation is identical.
/// </summary>
internal class DosBoxLaunchStrategy : ILaunchStrategy
{
    private readonly ILogger _logger;

    private static readonly string[] PriorityGameFormats = [".conf", ".bat", ".exe", ".com"];
    private static readonly List<string> ExtractionFormats = ["conf", "bat", "exe", "com"];

    /// <summary>
    ///     Content archives that DOSBox Pure loads natively. They are passed to the emulator
    ///     untouched so Pure keeps its per-content saves, save states and auto-start mappings.
    /// </summary>
    private static readonly string[] PureContentArchiveFormats = [".ZIP", ".DOSZ"];

    /// <summary>
    ///     Executable formats looked for inside a disc image. '.conf' is excluded because DOSBox
    ///     cannot open an image-internal conf file with '-conf'; only real mounted files can.
    /// </summary>
    private static readonly string[] ImageGameFormats = [".bat", ".exe", ".com"];

    // DOSBox .conf files are plain text and reference host paths. On Linux/macOS paths are
    // UTF-8, so write UTF-8 without a BOM (ASCII turned "Café ISO" into "Caf? ISO" and
    // imgmount could not find the file); Windows keeps the historical ASCII behavior for
    // DOSBox 0.74 codepage compatibility.
    private static readonly Encoding ConfFileEncoding =
        OperatingSystem.IsWindows() ? Encoding.ASCII : new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly IConfiguration _configuration;
    private readonly IDiscConverter _discConverter;
    private readonly IExtractionService _extractionService;
    private readonly IUserDialogService _messageBox;
    private readonly IMountChdFiles _mountChdFiles;
    private readonly IMountIsoFiles _mountIsoFiles;
    private readonly IExternalLinkService _externalLinks;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DosBoxLaunchStrategy" /> class.
    /// </summary>
    public DosBoxLaunchStrategy(IExtractionService extractionService, IConfiguration configuration,
        IUserDialogService messageBox, IMountChdFiles mountChdFiles, IMountIsoFiles mountIsoFiles,
        IDiscConverter discConverter, ILogger logger, IServiceProvider? serviceProvider = null,
        IExternalLinkService? externalLinks = null)
    {
        _extractionService = extractionService;
        _configuration = configuration;
        _messageBox = messageBox;
        _mountChdFiles = mountChdFiles;
        _mountIsoFiles = mountIsoFiles;
        _discConverter = discConverter;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _serviceProvider = serviceProvider;
        _externalLinks = externalLinks ?? new SystemExternalLinkService();
    }

    private readonly IServiceProvider? _serviceProvider;

    private T Resolve<T>() where T : notnull
    {
        var provider = _serviceProvider ??
                       throw new InvalidOperationException("Service provider is not available.");
        return provider.GetRequiredService<T>();
    }

    /// <inheritdoc />
    public int Priority => 25;

    /// <inheritdoc />
    public bool IsMatch(LaunchContext context)
    {
        if (string.IsNullOrEmpty(context.EmulatorName) ||
            string.IsNullOrEmpty(context.ResolvedFilePath))
        {
            return false;
        }

        var ext = Path.GetExtension(context.ResolvedFilePath).ToUpperInvariant();
        var isDosBoxPure = IsDosBoxPureEmulator(context);

        // Pure loads ZIP/DOSZ content itself, including when RetroArch selects the
        // dosbox_pure core through the launch parameters. Claim these before the
        // DOSBox-family gate: "RetroArch" alone is not a DOSBox emulator name.
        if (isDosBoxPure && PureContentArchiveFormats.Contains(ext))
            return true;

        if (!IsDosBoxEmulator(context))
            return false;

        if (Directory.Exists(context.ResolvedFilePath))
            return true;

        // .dosz is a DOSBox Pure container; classic DOSBox cannot read it.
        if (string.Equals(ext, ".DOSZ", StringComparison.Ordinal))
            return false;

        return ext is ".ZIP" or ".7Z" or ".RAR" or ".ISO" or ".CHD";
    }

    /// <inheritdoc />
    public async Task ExecuteAsync(LaunchContext context, ILauncherService launcher)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var ext = Path.GetExtension(context.ResolvedFilePath).ToUpperInvariant();

        // DOSBox Pure loads ZIP/DOSZ content itself. Extracting the archive would replace
        // the content identity and bypass Pure's per-content saves, save states and
        // auto-start mappings, so hand these containers to the emulator untouched.
        if (IsDosBoxPureEmulator(context) && PureContentArchiveFormats.Contains(ext))
        {
            _logger.Debug(
                $"[DosBoxLaunchStrategy] Passing DOSBox Pure content archive through without extraction: {context.ResolvedFilePath}");
            await launcher.LaunchRegularEmulatorAsync(
                context.ResolvedFilePath,
                context.EmulatorName,
                context.SystemManagerService!,
                context.EmulatorManager!,
                context.Parameters,
                context.WindowContext!,
                context.LoadingState,
                cancellationToken: context.CancellationToken);
            return;
        }

        switch (ext)
        {
            case ".ISO":
                await ExecuteIsoAsync(context, launcher);
                return;
            case ".CHD":
                await ExecuteChdAsync(context, launcher);
                return;
            default:
            {
                await using var session = new LaunchSession(_logger);

                try
                {
                    string workingDir;
                    if (Directory.Exists(context.ResolvedFilePath))
                    {
                        workingDir = context.ResolvedFilePath;
                    }
                    else
                    {
                        var (_, extractedDir) = await _extractionService.ExtractToTempAndGetLaunchFileAsync(
                            context.ResolvedFilePath, ExtractionFormats, context.CancellationToken);

                        if (string.IsNullOrEmpty(extractedDir) || !Directory.Exists(extractedDir))
                        {
                            _logger.Debug("[DosBoxLaunchStrategy] Extraction failed or temp directory not created");
                            return;
                        }

                        var tempDir = extractedDir;
                        session.AddResource("DosBox temporary extraction",
                            () => new ValueTask(CleanTempFolder.CleanupTempDirectoryAsync(tempDir)));
                        workingDir = extractedDir;
                    }

                    var gameFiles = FindAllGameFiles(workingDir);
                    if (gameFiles.Count == 0)
                    {
                        _logger.Debug($"[DosBoxLaunchStrategy] No game file (conf/bat/exe/com) found in {workingDir}");
                        // Expected user-input condition (archive contains no DOS executable): not a bug.
                        _logger.Information($"No DOS game executable found in: {context.ResolvedFilePath}");
                        await _messageBox.ShowAsync(UserDialogRequest.Error("Couldnotfindafilewiththeextensiondefined", "Error", additionalMessageKeys: ["Pleaseeditthissystemto"]));
                        return;
                    }

                    string selectedFile;
                    if (gameFiles.Count == 1)
                    {
                        selectedFile = gameFiles[0];
                        _logger.Debug($"[DosBoxLaunchStrategy] Single game file found, auto-selecting: {selectedFile}");
                    }
                    else if (GetOwnerWindow(context) is not { } owner)
                    {
                        // No owner window (e.g. headless/test run): pick the first file
                        selectedFile = gameFiles[0];
                        _logger.Debug(
                            "[DosBoxLaunchStrategy] No owner window available; auto-selecting the first game file");
                    }
                    else
                    {
                        var dialog = Resolve<DosBoxFileSelectionWindow>();
                        dialog.Initialize(gameFiles, workingDir);
                        await dialog.ShowDialog(owner);

                        if (string.IsNullOrEmpty(dialog.SelectedFilePath))
                        {
                            _logger.Debug("[DosBoxLaunchStrategy] User cancelled file selection");
                            return;
                        }

                        selectedFile = dialog.SelectedFilePath;
                        _logger.Debug($"[DosBoxLaunchStrategy] User selected file: {selectedFile}");
                    }

                    string confPath;
                    if (Path.GetExtension(selectedFile).Equals(".conf", StringComparison.OrdinalIgnoreCase))
                    {
                        confPath = selectedFile;
                    }
                    else
                    {
                        confPath = GenerateTempConf(workingDir, selectedFile);
                        session.AddResource("DosBox generated conf", () => TryDeleteConfFile(confPath));
                    }

                    var launchParameters = BuildLaunchParameters(context.Parameters);

                    await launcher.LaunchRegularEmulatorAsync(
                        confPath,
                        context.EmulatorName,
                        context.SystemManagerService!,
                        context.EmulatorManager!,
                        launchParameters,
                        context.WindowContext!,
                        context.LoadingState,
                        context.ResolvedFilePath,
                        context.CancellationToken);
                }
                catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
                {
                    _logger.Information("DOS game launch preparation cancelled for {File}", context.ResolvedFilePath);
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.Error(ex, $"[DosBoxLaunchStrategy] Error launching DOS game: {context.ResolvedFilePath}");
                    await _messageBox.CouldNotLaunchThisGameAsync(
                        PathHelper.ResolveLogFilePath(_configuration), _logger);
                }

                break;
            }
        }
    }

    /// <summary>
    ///     Determines whether the specified launch context targets a DOSBox-family emulator.
    /// </summary>
    internal static bool IsDosBoxEmulator(LaunchContext context)
    {
        var name = context.EmulatorName;
        var path = context.EmulatorManager?.EmulatorLocation ?? "";

        return name.Contains("DOSBox", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("DOSBox-X", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("DOSBox Staging", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("dosbox_pure", StringComparison.OrdinalIgnoreCase) ||
               path.Contains("dosbox", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Determines whether the launch context targets DOSBox Pure (the standalone
    ///     Unleashed build or the RetroArch core), which can load ZIP/DOSZ content natively.
    ///     RetroArch users normally keep the emulator named "RetroArch" and select the core
    ///     through <c>-L ...dosbox_pure_libretro.dll</c>, so the parameters are inspected too.
    /// </summary>
    internal static bool IsDosBoxPureEmulator(LaunchContext context)
    {
        return IsDosBoxPureName(context.EmulatorName) ||
               IsDosBoxPureName(context.EmulatorManager?.EmulatorLocation) ||
               IsDosBoxPureName(context.Parameters);
    }

    /// <summary>
    ///     Determines whether a name, path or parameter set identifies DOSBox Pure. Spaces,
    ///     hyphens and underscores are ignored, so "DOSBox Pure", "dosbox_pure" and
    ///     "DOSBox-Pure" all match.
    /// </summary>
    /// <param name="value">The emulator name, executable path or launch parameters.</param>
    /// <returns>True when the value identifies DOSBox Pure.</returns>
    internal static bool IsDosBoxPureName(string? value)
    {
        if (string.IsNullOrEmpty(value)) return false;

        var normalized = value.Replace(" ", "").Replace("-", "").Replace("_", "");
        return normalized.Contains("dosboxpure", StringComparison.OrdinalIgnoreCase);
    }

    private List<string> FindAllGameFiles(string directory)
    {
        var foundFiles = new List<string>();

        foreach (var format in PriorityGameFormats)
        {
            try
            {
                // MatchCasing.CaseInsensitive: scene archives routinely contain upper-case
                // executables (GAME.EXE), which a case-sensitive glob would miss on Linux.
                // AttributesToSkip.None keeps hidden/system entries discoverable like the old
                // SearchOption.AllDirectories overload did.
                var files = Directory.EnumerateFiles(directory, $"*{format}", new EnumerationOptions
                {
                    MatchCasing = MatchCasing.CaseInsensitive,
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.None
                });
                foundFiles.AddRange(files);
            }
            catch (Exception ex)
            {
                _logger.Debug($"[DosBoxLaunchStrategy] Error searching for *{format}: {ex.Message}");
            }
        }

        _logger.Debug($"[DosBoxLaunchStrategy] Found {foundFiles.Count} game file(s) in {directory}");
        return foundFiles;
    }

    private string GenerateTempConf(string gameDir, string executablePath)
    {
        var executableName = Path.GetFileName(executablePath);
        var executableDir = Path.GetDirectoryName(executablePath);
        // Never write the generated conf into the game folder itself: that folder may be the
        // user's real ROM directory (Group By Folder), and the fixed name could collide or
        // leave generated files behind. Use a unique single-use file under %TEMP%.
        var tempDir = Path.Combine(Path.GetTempPath(), "SimpleLauncher");
        Directory.CreateDirectory(tempDir);
        var confPath = Path.Combine(tempDir, $"{Guid.NewGuid():N}_dosbox.conf");

        string confContent;
        if (!string.IsNullOrEmpty(executableDir) &&
            !executableDir.Equals(gameDir, StringComparison.OrdinalIgnoreCase))
        {
            var relativeDir = executableDir.Replace(gameDir, "").TrimStart('\\', '/');
            confContent = string.Join("\r\n",
                "[dosbox]",
                "",
                "[autoexec]",
                "@echo off",
                $"mount c \"{gameDir}\"",
                "c:",
                $"cd {relativeDir}",
                executableName,
                "exit",
                "");
        }
        else
        {
            confContent = string.Join("\r\n",
                "[dosbox]",
                "",
                "[autoexec]",
                "@echo off",
                $"mount c \"{gameDir}\"",
                "c:",
                executableName,
                "exit",
                "");
        }

        File.WriteAllText(confPath, confContent, ConfFileEncoding);
        _logger.Debug($"[DosBoxLaunchStrategy] Generated conf file: {confPath}");

        return confPath;
    }

    private async Task ExecuteIsoAsync(LaunchContext context, ILauncherService launcher)
    {
        // PowerShell Mount-DiskImage is Windows-only. On Linux/macOS DOSBox mounts the ISO
        // itself through 'imgmount' and the launch file is listed from the ISO9660 directory.
        if (!OperatingSystem.IsWindows())
        {
            await ExecuteIsoWithImgmountAsync(context, launcher);
            return;
        }

        string mountPath;
        string selectedFile;
        // A concrete MountIsoFiles reports whether the PowerShell mount command actually
        // started; non-concrete test doubles keep the legacy behaviour of always attempting
        // the cleanup callback once their mount call has been invoked.
        var mountPossible = _mountIsoFiles is not MountIsoFiles;

        await using (var mountSession = new LaunchSession(_logger))
        {
            // Register cleanup before mounting: Mount-DiskImage may succeed while the helper
            // still fails to parse a drive letter (or times out/cancels), and that mount must
            // still be dismounted when the session ends. A mount rejected before starting
            // (restricted PowerShell policy/start failure) skips the dismount so a pre-existing
            // user mount of the same ISO is never touched.
            mountSession.AddResource("mounted ISO", () =>
            {
                if (!mountPossible)
                {
                    _logger.Debug(
                        $"[DosBoxLaunchStrategy] Skipping ISO dismount: the mount command did not start for {context.ResolvedFilePath}");
                    return ValueTask.CompletedTask;
                }

                _logger.Debug(
                    $"[DosBoxLaunchStrategy] Dismounting PowerShell ISO mount after scanning: {context.ResolvedFilePath}");
                return new ValueTask(_mountIsoFiles.ExecutePowerShellDismountCommandAsync(
                    context.ResolvedFilePath, _logger, _messageBox));
            });

            try
            {
                // 1. Mount ISO via PowerShell to scan for executables
                var driveLetter = _mountIsoFiles is MountIsoFiles concreteMount
                    ? await concreteMount.ExecutePowerShellMountCommandAsync(context.ResolvedFilePath, _logger,
                        _messageBox, possible => mountPossible = possible, context.CancellationToken)
                    : await _mountIsoFiles.ExecutePowerShellMountCommandAsync(context.ResolvedFilePath, _logger,
                        _messageBox, context.CancellationToken);
                if (string.IsNullOrEmpty(driveLetter))
                {
                    _logger.Debug("[DosBoxLaunchStrategy] Failed to mount ISO via PowerShell");
                    await _messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
                    return;
                }

                mountPath = $"{driveLetter}:\\";
                _logger.Debug($"[DosBoxLaunchStrategy] ISO mounted to {mountPath} for scanning");

                if (!await _mountIsoFiles.WaitForDirectoryToExistAsync(mountPath, 10000, 200, _logger,
                        context.CancellationToken))
                {
                    _logger.Debug($"[DosBoxLaunchStrategy] Mount path {mountPath} did not become available.");
                    await _messageBox.ThereWasAnErrorMountingTheFileAsync(_externalLinks, _configuration, logger: _logger);
                    return;
                }

                var gameFiles = FindAllGameFiles(mountPath);
                switch (gameFiles.Count)
                {
                    case 0:
                        _logger.Debug(
                            $"[DosBoxLaunchStrategy] No game file (conf/bat/exe/com) found on mounted ISO at {mountPath}");
                        // Expected user-input condition (ISO contains no DOS executable): not a bug.
                        _logger.Information($"No DOS game executable found in ISO: {context.ResolvedFilePath}");
                        await _messageBox.ShowAsync(UserDialogRequest.Error("Couldnotfindafilewiththeextensiondefined", "Error", additionalMessageKeys: ["Pleaseeditthissystemto"]));
                        return;
                    case 1:
                        selectedFile = gameFiles[0];
                        _logger.Debug(
                            $"[DosBoxLaunchStrategy] Single game file found on ISO, auto-selecting: {selectedFile}");
                        break;
                    default:
                    {
                        var owner = GetOwnerWindow(context);
                        if (owner is null)
                        {
                            // No owner window (e.g. headless/test run): pick the first file
                            selectedFile = gameFiles[0];
                            _logger.Debug(
                                "[DosBoxLaunchStrategy] No owner window available; auto-selecting the first game file on ISO");
                            break;
                        }

                        var dialog = Resolve<DosBoxFileSelectionWindow>();
                        dialog.Initialize(gameFiles, mountPath);
                        await dialog.ShowDialog(owner);

                        if (string.IsNullOrEmpty(dialog.SelectedFilePath))
                        {
                            _logger.Debug("[DosBoxLaunchStrategy] User cancelled file selection for ISO");
                            return;
                        }

                        selectedFile = dialog.SelectedFilePath;
                        _logger.Debug($"[DosBoxLaunchStrategy] User selected file from ISO: {selectedFile}");
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
            {
                _logger.Information("DOS ISO mount preparation cancelled for {File}", context.ResolvedFilePath);
                throw;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, $"[DosBoxLaunchStrategy] Error scanning ISO: {context.ResolvedFilePath}");
                await _messageBox.CouldNotLaunchThisGameAsync(
                    PathHelper.ResolveLogFilePath(_configuration), _logger);
                return;
            }
        }

        // 2. The mount session dismounted the PowerShell ISO after scanning.

        // 3. Generate conf that lets DOSBox mount the ISO natively via imgmount
        var confPath = GenerateIsoConf(mountPath, selectedFile, context.ResolvedFilePath);
        var launchParameters = BuildLaunchParameters(context.Parameters);

        await using var launchSession = new LaunchSession(_logger);
        launchSession.AddResource("DosBox generated ISO conf", () => TryDeleteConfFile(confPath));

        await launcher.LaunchRegularEmulatorAsync(
            confPath,
            context.EmulatorName,
            context.SystemManagerService!,
            context.EmulatorManager!,
            launchParameters,
            context.WindowContext!,
            context.LoadingState,
            context.ResolvedFilePath,
            context.CancellationToken);
    }

    private string GenerateIsoConf(string mountPath, string executablePath, string isoFilePath)
    {
        var executableName = Path.GetFileName(executablePath);
        var executableDir = Path.GetDirectoryName(executablePath);
        var tempDir = Path.Combine(Path.GetTempPath(), "SimpleLauncher");
        Directory.CreateDirectory(tempDir);
        var confPath = Path.Combine(tempDir, $"{Guid.NewGuid():N}_dosbox_iso.conf");

        string confContent;
        if (!string.IsNullOrEmpty(executableDir) &&
            !executableDir.TrimEnd('\\').Equals(mountPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            var relativeDir = executableDir.Replace(mountPath, "").TrimStart('\\', '/');
            confContent = string.Join("\r\n",
                "[dosbox]",
                "",
                "[autoexec]",
                "@echo off",
                $"imgmount d \"{isoFilePath}\" -t iso",
                "d:",
                $"cd {relativeDir}",
                executableName,
                "exit",
                "");
        }
        else
        {
            confContent = string.Join("\r\n",
                "[dosbox]",
                "",
                "[autoexec]",
                "@echo off",
                $"imgmount d \"{isoFilePath}\" -t iso",
                "d:",
                executableName,
                "exit",
                "");
        }

        File.WriteAllText(confPath, confContent, ConfFileEncoding);
        _logger.Debug($"[DosBoxLaunchStrategy] Generated ISO conf file: {confPath}");

        return confPath;
    }

    /// <summary>
    ///     Non-Windows fallback for ISO images: PowerShell Mount-DiskImage does not exist on
    ///     Linux/macOS, so DOSBox mounts the ISO itself through 'imgmount' and the executables
    ///     are listed from the ISO9660 directory (Windows mounts the same contents through
    ///     PowerShell and scans the drive).
    /// </summary>
    private async Task ExecuteIsoWithImgmountAsync(LaunchContext context, ILauncherService launcher)
    {
        var isoPath = context.ResolvedFilePath;

        try
        {
            var gameFiles = FindGameFilesInImage(isoPath);
            if (gameFiles.Count == 0)
            {
                _logger.Debug($"[DosBoxLaunchStrategy] No game file (bat/exe/com) found in ISO image at {isoPath}");
                // Expected user-input condition (ISO contains no DOS executable): not a bug.
                _logger.Information($"No DOS game executable found in ISO: {isoPath}");
                await _messageBox.ShowAsync(UserDialogRequest.Error("Couldnotfindafilewiththeextensiondefined", "Error", additionalMessageKeys: ["Pleaseeditthissystemto"]));
                return;
            }

            var selectedFile = await SelectGameFileFromImageAsync(context, gameFiles);
            if (selectedFile == null) return; // user cancelled

            var confPath = GenerateImageConf(isoPath, "iso", selectedFile);
            var launchParameters = BuildLaunchParameters(context.Parameters);

            await using var session = new LaunchSession(_logger);
            session.AddResource("DosBox generated ISO conf", () => TryDeleteConfFile(confPath));

            await launcher.LaunchRegularEmulatorAsync(
                confPath,
                context.EmulatorName,
                context.SystemManagerService!,
                context.EmulatorManager!,
                launchParameters,
                context.WindowContext!,
                context.LoadingState,
                isoPath,
                context.CancellationToken);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            _logger.Information("DOS ISO imgmount launch preparation cancelled for {File}", isoPath);
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, $"[DosBoxLaunchStrategy] Error launching ISO: {isoPath}");
            await _messageBox.CouldNotLaunchThisGameAsync(
                PathHelper.ResolveLogFilePath(_configuration), _logger);
        }
    }

    private static string BuildLaunchParameters(string parameters)
    {
        var launchParameters = parameters ?? "";
        if (!launchParameters.Contains("-conf", StringComparison.OrdinalIgnoreCase))
        {
            launchParameters = string.IsNullOrWhiteSpace(launchParameters)
                ? "-conf %ROM%"
                : launchParameters.Contains("%ROM%", StringComparison.OrdinalIgnoreCase)
                    ? launchParameters.Replace("%ROM%", "-conf %ROM%", StringComparison.OrdinalIgnoreCase)
                    : $"-conf %ROM% {launchParameters}";
        }

        return launchParameters;
    }

    private async Task ExecuteChdAsync(LaunchContext context, ILauncherService launcher)
    {
        // CHDMounter + Dokan are Windows-only. On Linux/macOS the image is converted with the
        // managed CHDSharp decoder and mounted inside DOSBox with 'imgmount' instead.
        if (!OperatingSystem.IsWindows())
        {
            await ExecuteChdWithConversionAsync(context, launcher);
            return;
        }

        try
        {
            await using var mountedDrive =
                await _mountChdFiles.MountAsync(context.ResolvedFilePath, "iso9660", _logger, _messageBox,
                    context.CancellationToken);

            if (!mountedDrive.IsMounted)
            {
                _logger.Debug("[DosBoxLaunchStrategy] Failed to mount CHD via CHDMounter");
                return;
            }

            var mountPath = mountedDrive.MountedPath;
            _logger.Debug($"[DosBoxLaunchStrategy] CHD mounted at {mountPath} via CHDMounter");

            var gameFiles = FindAllGameFiles(mountPath);
            if (gameFiles.Count == 0)
            {
                _logger.Debug(
                    $"[DosBoxLaunchStrategy] No game file (conf/bat/exe/com) found on mounted CHD at {mountPath}");
                // Expected user-input condition (CHD contains no DOS executable): not a bug.
                _logger.Information($"No DOS game executable found in CHD: {context.ResolvedFilePath}");
                await _messageBox.ShowAsync(UserDialogRequest.Error("Couldnotfindafilewiththeextensiondefined", "Error", additionalMessageKeys: ["Pleaseeditthissystemto"]));
                return;
            }

            string selectedFile;
            if (gameFiles.Count == 1)
            {
                selectedFile = gameFiles[0];
                _logger.Debug($"[DosBoxLaunchStrategy] Single game file found on CHD, auto-selecting: {selectedFile}");
            }
            else if (GetOwnerWindow(context) is not { } owner)
            {
                // No owner window (e.g. headless/test run): pick the first file
                selectedFile = gameFiles[0];
                _logger.Debug(
                    "[DosBoxLaunchStrategy] No owner window available; auto-selecting the first game file on CHD");
            }
            else
            {
                var dialog = Resolve<DosBoxFileSelectionWindow>();
                dialog.Initialize(gameFiles, mountPath);
                await dialog.ShowDialog(owner);

                if (string.IsNullOrEmpty(dialog.SelectedFilePath))
                {
                    _logger.Debug("[DosBoxLaunchStrategy] User cancelled file selection for CHD");
                    return;
                }

                selectedFile = dialog.SelectedFilePath;
                _logger.Debug($"[DosBoxLaunchStrategy] User selected file from CHD: {selectedFile}");
            }

            var confPath = GenerateChdConf(mountPath, selectedFile);
            var launchParameters = BuildLaunchParameters(context.Parameters);

            await using var launchSession = new LaunchSession(_logger);
            launchSession.AddResource("DosBox generated CHD conf", () => TryDeleteConfFile(confPath));

            await launcher.LaunchRegularEmulatorAsync(
                confPath,
                context.EmulatorName,
                context.SystemManagerService!,
                context.EmulatorManager!,
                launchParameters,
                context.WindowContext!,
                context.LoadingState,
                context.ResolvedFilePath,
                context.CancellationToken);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            _logger.Information("DOS CHD launch preparation cancelled for {File}", context.ResolvedFilePath);
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, $"[DosBoxLaunchStrategy] Error launching CHD: {context.ResolvedFilePath}");
            await _messageBox.CouldNotLaunchThisGameAsync(
                PathHelper.ResolveLogFilePath(_configuration), _logger);
        }
    }

    /// <summary>
    ///     Non-Windows fallback for CHD images: CHDMounter/Dokan do not exist on Linux/macOS, so
    ///     the image is converted with the managed CHDSharp decoder (CUE/BIN for CDs, ISO for
    ///     DVDs), its files are listed from the cooked ISO9660 data track, and DOSBox mounts the
    ///     converted image itself through 'imgmount' (Windows mounts the same contents through a
    ///     Dokan drive). The converted files are deleted once DOSBox exits.
    /// </summary>
    private async Task ExecuteChdWithConversionAsync(LaunchContext context, ILauncherService launcher)
    {
        var chdPath = context.ResolvedFilePath;
        string? convertedPath;
        var imageType = "cdrom"; // imgmount type: a CUE/BIN pair is a CD-ROM, an ISO a plain image
        await using var session = new LaunchSession(_logger);

        try
        {
            context.LoadingState?.SetLoadingState(true, "Converting CHD...");
            try
            {
                convertedPath = await _discConverter.ConvertChdToCueBinAsync(chdPath, context.CancellationToken);
                if (convertedPath == null)
                {
                    // DVDs are not CD images; CHDSharp extracts them straight to an ISO.
                    convertedPath = await _discConverter.ConvertChdToIsoAsync(chdPath, context.CancellationToken);
                    imageType = "iso";
                }
            }
            finally
            {
                context.LoadingState?.SetLoadingState(false);
            }

            if (convertedPath == null)
            {
                // Conversion details are logged by the converter (expected user-data condition).
                _logger.Debug($"[DosBoxLaunchStrategy] Could not convert CHD image: {chdPath}");
                await _messageBox.ThereWasAnErrorLaunchingThisGameAsync(
                    PathHelper.ResolveLogFilePath(_configuration), _logger);
                return;
            }

            session.AddResource("CHD conversion output", () => CleanupConvertedImageFiles(convertedPath));

            // The cooked CUE/BIN data track and an extracted ISO are both ISO9660 images.
            var listingPath = Path.ChangeExtension(convertedPath, ".bin");
            if (!File.Exists(listingPath)) listingPath = convertedPath;

            var gameFiles = FindGameFilesInImage(listingPath);
            if (gameFiles.Count == 0)
            {
                _logger.Debug($"[DosBoxLaunchStrategy] No game file (bat/exe/com) found in CHD image at {listingPath}");
                // Expected user-input condition (image contains no DOS executable): not a bug.
                _logger.Information($"No DOS game executable found in CHD: {chdPath}");
                await _messageBox.ShowAsync(UserDialogRequest.Error("Couldnotfindafilewiththeextensiondefined", "Error", additionalMessageKeys: ["Pleaseeditthissystemto"]));
                return;
            }

            var selectedFile = await SelectGameFileFromImageAsync(context, gameFiles);
            if (selectedFile == null) return; // user cancelled

            var confPath = GenerateImageConf(convertedPath, imageType, selectedFile);
            var launchParameters = BuildLaunchParameters(context.Parameters);
            session.AddResource("DosBox generated CHD conf", () => TryDeleteConfFile(confPath));

            await launcher.LaunchRegularEmulatorAsync(
                confPath,
                context.EmulatorName,
                context.SystemManagerService!,
                context.EmulatorManager!,
                launchParameters,
                context.WindowContext!,
                context.LoadingState,
                chdPath,
                context.CancellationToken);
        }
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            _logger.Information("DOS CHD conversion launch preparation cancelled for {File}", chdPath);
            throw;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, $"[DosBoxLaunchStrategy] Error launching CHD: {chdPath}");
            await _messageBox.CouldNotLaunchThisGameAsync(
                PathHelper.ResolveLogFilePath(_configuration), _logger);
        }
    }

    /// <summary>
    ///     Returns the DOS executables inside a disc image (ordered by format priority), listed
    ///     from the cooked ISO9660 data track with the primary 8.3 names DOSBox itself shows.
    /// </summary>
    private List<string> FindGameFilesInImage(string imagePath)
    {
        var listedFiles = Iso9660ImageReader.ListFiles(imagePath, _logger);
        var gameFiles = new List<string>();

        foreach (var format in ImageGameFormats)
            gameFiles.AddRange(listedFiles
                .Where(file => file.EndsWith(format, StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file, StringComparer.OrdinalIgnoreCase));

        _logger.Debug($"[DosBoxLaunchStrategy] Found {gameFiles.Count} game file(s) in image at {imagePath}");
        return gameFiles;
    }

    /// <summary>
    ///     Asks the user to choose between multiple DOS executables found inside a disc image
    ///     (auto-selects when there is only one, or when no owner window is available). Returns
    ///     the image-relative path ('/'-separated) of the selected file, or null on cancel.
    /// </summary>
    private async Task<string?> SelectGameFileFromImageAsync(LaunchContext context, List<string> gameFiles)
    {
        if (gameFiles.Count == 1)
        {
            _logger.Debug(
                $"[DosBoxLaunchStrategy] Single game file found in disc image, auto-selecting: {gameFiles[0]}");
            return gameFiles[0];
        }

        var owner = GetOwnerWindow(context);
        if (owner is null)
        {
            // No owner window (e.g. headless/test run): pick the first file
            _logger.Debug(
                "[DosBoxLaunchStrategy] No owner window available; auto-selecting the first game file in the disc image");
            return gameFiles[0];
        }

        // The listing is image-relative; give the dialog a DOS-style root so it can display
        // relative folder names and return the selected image-relative path.
        const string imageRoot = "d:/";
        var dialog = Resolve<DosBoxFileSelectionWindow>();
        dialog.Initialize(gameFiles.Select(file => imageRoot + file).ToList(), imageRoot);
        await dialog.ShowDialog(owner);

        if (string.IsNullOrEmpty(dialog.SelectedFilePath))
        {
            _logger.Debug("[DosBoxLaunchStrategy] User cancelled file selection for the disc image");
            return null;
        }

        _logger.Debug($"[DosBoxLaunchStrategy] User selected file from the disc image: {dialog.SelectedFilePath}");
        return dialog.SelectedFilePath.StartsWith(imageRoot, StringComparison.OrdinalIgnoreCase)
            ? dialog.SelectedFilePath[imageRoot.Length..]
            : dialog.SelectedFilePath;
    }

    /// <summary>
    ///     Generates a DOSBox conf that mounts the converted disc image with 'imgmount' and runs
    ///     the selected executable from it.
    /// </summary>
    private string GenerateImageConf(string imagePath, string imageType, string relativeFilePath)
    {
        var executableName = Path.GetFileName(relativeFilePath);
        var relativeDir = Path.GetDirectoryName(relativeFilePath)?.Replace('/', '\\') ?? "";
        var tempDir = Path.Combine(Path.GetTempPath(), "SimpleLauncher");
        Directory.CreateDirectory(tempDir);
        var confPath = Path.Combine(tempDir, $"{Guid.NewGuid():N}_dosbox_{imageType}.conf");

        var lines = new List<string>
        {
            "[dosbox]",
            "",
            "[autoexec]",
            "@echo off",
            $"imgmount d \"{imagePath}\" -t {imageType}",
            "d:"
        };
        if (!string.IsNullOrEmpty(relativeDir)) lines.Add($"cd {relativeDir}");
        lines.Add(executableName);
        lines.Add("exit");
        lines.Add("");

        File.WriteAllText(confPath, string.Join("\r\n", lines), ConfFileEncoding);
        _logger.Debug($"[DosBoxLaunchStrategy] Generated image conf file: {confPath}");

        return confPath;
    }

    /// <summary>
    ///     Deletes the temporary image files produced by a CHD conversion. Multi-track and
    ///     GD-ROM conversions produce per-track <c>.bin</c> files in addition to the CUE/BIN
    ///     pair, so everything sharing the conversion's unique base name is removed. Cleanup
    ///     failures are logged at Debug: the next startup cleanup of %TEMP%\SimpleLauncher
    ///     removes any file left behind.
    /// </summary>
    private void CleanupConvertedImageFiles(string? convertedPath)
    {
        if (string.IsNullOrEmpty(convertedPath)) return;

        try
        {
            var directory = Path.GetDirectoryName(convertedPath);
            if (string.IsNullOrEmpty(directory))
            {
                if (File.Exists(convertedPath)) File.Delete(convertedPath);
                _logger.Debug($"[DosBoxLaunchStrategy] Deleted converted CHD image files: {convertedPath}");
                return;
            }

            // Multi-track and GD-ROM conversions produce per-track .bin files in addition
            // to the CUE/BIN pair; remove everything sharing the conversion's GUID base name.
            var baseName = Path.GetFileNameWithoutExtension(convertedPath);
            foreach (var file in Directory.EnumerateFiles(directory, baseName + "*"))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.Debug(
                        $"[DosBoxLaunchStrategy] Failed to delete converted CHD image file '{file}': {ex.Message}");
                }
            }

            _logger.Debug($"[DosBoxLaunchStrategy] Deleted converted CHD image files: {convertedPath}");
        }
        catch (Exception ex)
        {
            _logger.Debug(
                $"[DosBoxLaunchStrategy] Failed to delete converted CHD image files {convertedPath}: {ex.Message}");
        }
    }

    /// <summary>
    ///     Resolves the window to own the file-selection dialog: the launch context's
    ///     platform window, falling back to the application main window.
    /// </summary>
    private static Window? GetOwnerWindow(LaunchContext context)
    {
        return context.WindowContext?.PlatformWindow as Window
               ?? (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
    }

    private string GenerateChdConf(string mountPath, string executablePath)
    {
        var executableName = Path.GetFileName(executablePath);
        var executableDir = Path.GetDirectoryName(executablePath);
        var driveLetter = mountPath[0];
        var tempDir = Path.Combine(Path.GetTempPath(), "SimpleLauncher");
        Directory.CreateDirectory(tempDir);
        var confPath = Path.Combine(tempDir, $"{Guid.NewGuid():N}_dosbox_chd.conf");

        string confContent;
        if (!string.IsNullOrEmpty(executableDir) &&
            !executableDir.TrimEnd('\\').Equals(mountPath.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            var relativeDir = executableDir.Replace(mountPath, "").TrimStart('\\', '/');
            confContent = string.Join("\r\n",
                "[dosbox]",
                "",
                "[autoexec]",
                "@echo off",
                $"mount {char.ToLowerInvariant(driveLetter)} \"{mountPath}\" -t cdrom",
                $"{char.ToLowerInvariant(driveLetter)}:",
                $"cd {relativeDir}",
                executableName,
                "exit",
                "");
        }
        else
        {
            confContent = string.Join("\r\n",
                "[dosbox]",
                "",
                "[autoexec]",
                "@echo off",
                $"mount {char.ToLowerInvariant(driveLetter)} \"{mountPath}\" -t cdrom",
                $"{char.ToLowerInvariant(driveLetter)}:",
                executableName,
                "exit",
                "");
        }

        File.WriteAllText(confPath, confContent, ConfFileEncoding);
        _logger.Debug($"[DosBoxLaunchStrategy] Generated CHD conf file: {confPath}");

        return confPath;
    }

    /// <summary>
    ///     Deletes a generated DOSBox conf file after use. Cleanup failures are logged at Debug:
    ///     the next startup cleanup of %TEMP%\SimpleLauncher removes any file left behind.
    /// </summary>
    private void TryDeleteConfFile(string confPath)
    {
        try
        {
            if (File.Exists(confPath)) File.Delete(confPath);
            _logger.Debug($"[DosBoxLaunchStrategy] Deleted temporary conf file: {confPath}");
        }
        catch (Exception ex)
        {
            _logger.Debug($"[DosBoxLaunchStrategy] Failed to delete temporary conf file {confPath}: {ex.Message}");
        }
    }
}
