using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Win32;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Services.GameLauncher.Strategies;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.GameLauncher.MountFiles;

namespace SimpleLauncher.Avalonia.Services.GameLauncher;

internal partial class LauncherService
{
    #region Helpers

    /// <summary>
    ///     Updates play time statistics, records play history, and reports to the stats API.
    ///     Port of the WPF GameLauncherService.UpdateStatsAndPlayCountAsync.
    /// </summary>
    private async Task UpdateStatsAndPlayCountAsync(
        TimeSpan playTime, string filePath, string systemName,
        string emulatorName, ILoadingState? loadingStateProvider = null)
    {
        // Update per-system play time in settings
        try
        {
            _settings.UpdateSystemPlayTime(systemName, playTime);
            await _settings.SaveAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error updating system play time in settings");
        }

        // WPF parity: show "Playtime: h:mm:ss" toast and clear the status bar.
        if (loadingStateProvider is ILaunchFeedback launchFeedback)
        {
            var totalHours = (int)playTime.TotalHours;
            var playTimeFormatted = string.Format(
                CultureInfo.InvariantCulture, "{0}:{1:D2}:{2:D2}",
                totalHours, playTime.Minutes, playTime.Seconds);
            var playTimeLabel = _localization.GetString("Playtime", "Playtime:");
            launchFeedback.ShowToast("Simple Launcher", $"{playTimeLabel} {playTimeFormatted}");
            launchFeedback.SetStatusText("");
        }

        // Record play history
        try
        {
            await _playHistoryManager.RecordPlayAsync(filePath, systemName, (long)playTime.TotalSeconds);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error updating play history");
        }

        // Report to stats API (fire-and-forget)
        _ = _stats.CallApiAsync(emulatorName);
    }

    /// <inheritdoc />
    public void ReportGameLaunchStarted()
    {
        // Strategies that start the process themselves (e.g. Commander Genius) call this
        // so the launch pipeline records play history/stats after the process exits.
        MarkGameLaunchStarted();
    }

    /// <summary>
    ///     True when the emulator display name or executable path contains one of the
    ///     keywords (WPF parity: emulator behavior is keyed on either name or path).
    /// </summary>
    private static bool EmulatorMatches(string emulatorName, string emulatorLocation, params string[] keywords)
    {
        return keywords.Any(keyword =>
            emulatorName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
            emulatorLocation.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Decides whether an archive must be extracted to a temporary folder before launch.
    ///     DOSBox Pure reads ZIP content natively, so the Easy Mode DOS systems (which set
    ///     <c>ExtractFileBeforeLaunch</c> for classic DOSBox) must not extract it.
    /// </summary>
    /// <param name="extractFileBeforeLaunch">The system's configured extraction flag.</param>
    /// <param name="emulatorName">The emulator display name.</param>
    /// <param name="emulatorLocation">The emulator executable or folder.</param>
    /// <param name="rawEmulatorParameters">The configured launch parameters.</param>
    /// <returns>True when the archive should be extracted to real files first.</returns>
    internal static bool RequiresRealArchiveFiles(bool extractFileBeforeLaunch, string emulatorName,
        string emulatorLocation, string rawEmulatorParameters)
    {
        if (DosBoxLaunchStrategy.IsDosBoxPureName(emulatorName) ||
            DosBoxLaunchStrategy.IsDosBoxPureName(emulatorLocation) ||
            DosBoxLaunchStrategy.IsDosBoxPureName(rawEmulatorParameters))
            return false;

        return extractFileBeforeLaunch ||
               EmulatorMatches(emulatorName, emulatorLocation,
                   "DuckStation", "Azahar", "Citra", "Ootake", "SameBoy") ||
               emulatorName.Contains("Ymir", StringComparison.OrdinalIgnoreCase) ||
               emulatorName.Contains("Yumir", StringComparison.OrdinalIgnoreCase) ||
               IsYmirEmulatorLocation(emulatorLocation);
    }

    /// <summary>
    ///     Determines which launchable file to look for inside a mounted CHD image for the
    ///     given emulator, and whether the image should be mounted at all. Emulators that
    ///     read .chd natively (RetroArch, DuckStation, PCSX2, ...) return <see cref="ChdGameFileKind.None" />.
    ///     Mirrors the emulator gate of the WPF ChdMountStrategy.
    /// </summary>
    private static ChdGameFileKind GetChdGameFileKind(string emulatorName, string? emulatorLocation)
    {
        var loc = emulatorLocation ?? string.Empty;

        if (emulatorName.Contains("RetroArch", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("retroarch.exe", StringComparison.OrdinalIgnoreCase))
        {
            return ChdGameFileKind.None;
        }

        if (emulatorName.Contains("RPCS3", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("rpcs3", StringComparison.OrdinalIgnoreCase))
        {
            return ChdGameFileKind.EbootBin;
        }

        if (emulatorName.Contains("Xenia", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("xenia", StringComparison.OrdinalIgnoreCase))
        {
            return ChdGameFileKind.DefaultXex;
        }

        if (emulatorName.Contains("Xemu", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("xemu", StringComparison.OrdinalIgnoreCase))
        {
            return ChdGameFileKind.ImageIso;
        }

        if (emulatorName.Contains("Cxbx", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("cxbx", StringComparison.OrdinalIgnoreCase))
        {
            return ChdGameFileKind.DefaultXbe;
        }

        if (emulatorName.Contains("Gens", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("gens.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("CDi", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("CD-i", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("wcdiemu", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Kega Fusion", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Fusion", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("fusion.exe", StringComparison.OrdinalIgnoreCase))
        {
            return ChdGameFileKind.BinFile;
        }

        if (emulatorName.Contains("Genesis Plus GX", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("gen_sdl.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("4do", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("4do.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("blastem", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("blastem.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("FBAlpha", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("FB Alpha", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("FinalBurnAlpha", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Final Burn Alpha", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("fba64.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("FBNeo", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("FB Neo", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("FinalBurnNeo", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Final Burn Neo", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("fbneo64.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Mednafen", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("mednafen", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Mesen", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("Mesen.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Nebula", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("nebula.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("PCSX-Redux", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("PCSX Redux", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("pcsx-redux", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("PicoDrive", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Pico Drive", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("PicoDrive.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("raine", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("raine.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Tsugaru", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("Tsugaru_CUI.exe", StringComparison.OrdinalIgnoreCase) ||
            emulatorName.Contains("Yabause", StringComparison.OrdinalIgnoreCase) ||
            loc.Contains("yabause.exe", StringComparison.OrdinalIgnoreCase))
        {
            return ChdGameFileKind.CueFile;
        }

        return ChdGameFileKind.None;
    }

    /// <summary>
    ///     Locates the launchable file inside a mounted CHD drive for the given emulator
    ///     (mirror of the WPF ChdMountStrategy file selection).
    /// </summary>
    private string? FindGameFileInMountedChd(string mountedPath, ChdGameFileKind kind)
    {
        return kind switch
        {
            ChdGameFileKind.EbootBin => FindEbootBin.FindEbootBinRecursive(mountedPath, _logger, _logger),
            ChdGameFileKind.DefaultXex => FindDefaultXex.Find(mountedPath, _logger),
            ChdGameFileKind.ImageIso => FindImageIso.Find(mountedPath, _logger),
            ChdGameFileKind.DefaultXbe => FindDefaultXbe.Find(mountedPath, _logger),
            ChdGameFileKind.BinFile => FindBinFile.Find(mountedPath, _logger),
            ChdGameFileKind.CueFile => FindCueFile.Find(mountedPath, _logger),
            _ => null
        };
    }

    /// <summary>
    ///     Kinds of launchable files that can be located inside a mounted CHD image.
    /// </summary>
    private enum ChdGameFileKind
    {
        None,
        EbootBin,
        DefaultXex,
        ImageIso,
        DefaultXbe,
        BinFile,
        CueFile
    }

    private void LogBatchFileContentsOnError(string batchFilePath)
    {
        try
        {
            if (File.Exists(batchFilePath))
            {
                var contents = File.ReadAllText(batchFilePath);
                _logger.Debug("Batch file contents for '{BatchFilePath}':\n{Contents}", batchFilePath, contents);
                _logger.Debug("End of batch file contents");
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not read batch file contents for logging: {BatchFilePath}", batchFilePath);
        }
    }

    /// <summary>
    ///     Extracts the URL from a .url internet shortcut file (URL=... line).
    /// </summary>
    private string? ExtractUrlFromShortcutFile(string shortcutPath)
    {
        try
        {
            foreach (var line in File.ReadAllLines(shortcutPath))
            {
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    return line["URL=".Length..].Trim();
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to read .url shortcut {Path}", shortcutPath);
        }

        return null;
    }

    /// <summary>
    ///     Checks the Windows registry (HKEY_CLASSES_ROOT) for a registered handler for the
    ///     given URL protocol. Port of the WPF GameLauncherService.IsProtocolRegistered.
    ///     Callers must guard with <see cref="OperatingSystem.IsWindows()" />.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private bool IsProtocolRegistered(string protocol)
    {
        if (string.IsNullOrEmpty(protocol)) return false;

        try
        {
            // Protocol names are case-insensitive in the registry, but typically stored lowercase
            using var protocolKey = Registry.ClassesRoot.OpenSubKey(protocol.ToLowerInvariant());
            if (protocolKey == null)
            {
                _logger.Debug("[IsProtocolRegistered] Protocol key '{Protocol}' not found in HKEY_CLASSES_ROOT",
                    protocol.ToLowerInvariant());
                return false;
            }

            // A protocol is considered "registered" if it has a command handler (shell\open\command)
            using var shellOpenCommandKey = protocolKey.OpenSubKey(@"shell\open\command");
            if (shellOpenCommandKey == null)
            {
                _logger.Debug(@"[IsProtocolRegistered] 'shell\open\command' subkey not found for protocol '{Protocol}'.",
                    protocol.ToLowerInvariant());
                return false;
            }

            var command = shellOpenCommandKey.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(command))
            {
                _logger.Debug("[IsProtocolRegistered] Command handler is empty for protocol '{Protocol}'",
                    protocol.ToLowerInvariant());
                return false;
            }

            _logger.Debug("[IsProtocolRegistered] Protocol '{Protocol}' is registered with command: '{Command}'",
                protocol.ToLowerInvariant(), command);
            return true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error checking if protocol '{Protocol}' is registered", protocol);
            _logger.Debug(ex, "[IsProtocolRegistered] Error checking protocol '{Protocol}':", protocol);
            return false;
        }
    }

    /// <summary>
    ///     Determines whether the configured emulator location refers to the Ymir/Yumir
    ///     emulator. Matches the executable's file name or its containing folder name
    ///     exactly ("Ymir"/"Yumir") instead of a substring of the whole path, so unrelated
    ///     paths that merely contain "ymir" (e.g. "...\Skymir\...") do not force extraction.
    /// </summary>
    /// <param name="emulatorLocation">The configured emulator executable path (may be a folder).</param>
    /// <returns>True when the location points at (or into) a Ymir/Yumir installation.</returns>
    private static bool IsYmirEmulatorLocation(string? emulatorLocation)
    {
        if (string.IsNullOrWhiteSpace(emulatorLocation)) return false;

        var fileName = Path.GetFileNameWithoutExtension(emulatorLocation);
        if (fileName.Equals("Ymir", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("Yumir", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var parentPath =
            Path.GetDirectoryName(emulatorLocation.TrimEnd(Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar));
        var parentName = Path.GetFileName(parentPath ?? string.Empty);
        return parentName.Equals("Ymir", StringComparison.OrdinalIgnoreCase) ||
               parentName.Equals("Yumir", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Keeps only the most recent emulator output, up to a fixed character budget.
    /// </summary>
    /// <remarks>
    ///     Emulators can log indefinitely (Xenia in particular). Buffering the whole stream and then
    ///     calling <c>StringBuilder.ToString()</c> exhausted memory and crashed the launch pipeline
    ///     with an <see cref="OutOfMemoryException" /> (bug 70321). The tail is kept because emulator
    ///     error diagnostics are normally written last.
    /// </remarks>
    internal sealed class BoundedOutputBuffer
    {
        private const int MaxCharacters = 64 * 1024;
        private readonly LinkedList<string> _lines = new();
        private readonly Lock _gate = new();
        private int _characters;

        public void AppendLine(string line)
        {
            if (line.Length > MaxCharacters) line = line[^MaxCharacters..];

            lock (_gate)
            {
                if (_lines.Count > 0) _characters += Environment.NewLine.Length;
                _lines.AddLast(line);
                _characters += line.Length;

                while (_characters > MaxCharacters && _lines.First is { } first)
                {
                    var excess = _characters - MaxCharacters;
                    var firstCost = first.Value.Length + (_lines.Count > 1 ? Environment.NewLine.Length : 0);
                    if (excess >= first.Value.Length)
                    {
                        // Drop the oldest line whole; this also removes the separator before
                        // the next line (if any).
                        _lines.RemoveFirst();
                        _characters -= firstCost;
                        continue;
                    }

                    // Trim only the front of the oldest line. Dropping the whole line would
                    // discard a single long emulator line as soon as one short line follows.
                    var keep = first.Value.Length - excess;
                    var trimmed = first.Value[^keep..];
                    _lines.RemoveFirst();
                    _lines.AddFirst(trimmed);
                    _characters -= excess;
                }

                if (_lines.Count == 0) _characters = 0;
            }
        }

        public override string ToString()
        {
            lock (_gate)
            {
                return string.Join(Environment.NewLine, _lines);
            }
        }
    }

    #endregion
}
