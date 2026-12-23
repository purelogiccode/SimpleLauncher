using SimpleLauncher.Core.Interfaces;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;

namespace SimpleLauncher.Avalonia.Services.GameLauncher;

/// <summary>
///     Resolves the configured emulator parameter template for a launch: replaces placeholders,
///     preserves explicit ROM/name placeholders, and appends the ROM path (or bare ROM name for
///     MAME/Raine) when the parameters contain no game placeholder.
/// </summary>
internal static class EmulatorArgumentBuilder
{
    /// <summary>
    ///     Builds the final command-line argument string for the emulator process.
    /// </summary>
    /// <param name="actualFilePath">The post-mount/extraction file or folder to launch.</param>
    /// <param name="launchParameters">The raw emulator parameter template.</param>
    /// <param name="systemManager">The selected system configuration.</param>
    /// <param name="resolvedEmulatorFolderPath">The resolved emulator executable folder.</param>
    /// <param name="isMame">Whether the emulator is in the MAME family.</param>
    /// <param name="isRaine">Whether the emulator is Raine.</param>
    /// <param name="actualExtension">The lower-case extension of the actual launch target.</param>
    /// <param name="logger">The logger for stripped-path diagnostics.</param>
    /// <returns>The resolved argument string passed to the process.</returns>
    internal static string BuildArguments(
        string actualFilePath,
        string launchParameters,
        ISystemManager systemManager,
        string resolvedEmulatorFolderPath,
        bool isMame,
        bool isRaine,
        string actualExtension,
        ILogger logger)
    {
        // Folder cards (Group Files by Folder) pass a directory: its folder name is
        // the ROM name, not "folder name without extension".
        var romName = Directory.Exists(actualFilePath)
            ? Path.GetFileName(actualFilePath)
            : Path.GetFileNameWithoutExtension(actualFilePath);

        var romSystemFolder = PathHelper.FindContainingSystemFolder(
            systemManager.SystemFolders,
            systemManager.PrimarySystemFolder,
            actualFilePath);
        var resolvedParameters = PathHelper.ResolveParameterString(
            launchParameters,
            systemManager.SystemFolders,
            resolvedEmulatorFolderPath,
            actualFilePath,
            romSystemFolder,
            romName);

        // Argument fallback (from the original launcher): when the parameter string
        // contains no ROM placeholder, append the ROM path (or bare ROM name for
        // MAME/Raine) so emulators with bare flags still receive the game.
        // Legacy per-game placeholders (%ROMFILE%, %ROMNAME%, %GAME%, $...$, {...})
        // count as well: they are substituted by ResolveParameterString, so
        // appending would duplicate the ROM.
        var containsRomPlaceholder = launchParameters.Contains("%ROM%", StringComparison.OrdinalIgnoreCase) ||
                                     PathHelper.ContainsGameSpecificPlaceholder(launchParameters);
        var containsNamePlaceholder = launchParameters.Contains("%NAME%", StringComparison.OrdinalIgnoreCase);
        if (containsRomPlaceholder || containsNamePlaceholder ||
            PathHelper.ContainsGameSpecificPlaceholder(resolvedParameters))
        {
            return resolvedParameters;
        }

        // Trim both ends: a stray leading empty line in the parameters (bug 67575)
        // must not reach the command line.
        var trimmedParameters = resolvedParameters.Trim();
        var space = string.IsNullOrWhiteSpace(trimmedParameters) || trimmedParameters.EndsWith('=')
            ? ""
            : " ";

        // Recompute from the post-extraction path: a .cue extracted from a .zip
        // must still be treated as NeoGeo CD.
        var isNeoGeoCd = actualExtension is ".cue" or ".iso" or ".bin";
        if ((isMame || isRaine) && !isNeoGeoCd)
        {
            // MAME/Raine: stripped path call - launch by ROM name
            logger.Debug("Stripped path call detected. Launching: {RomName}", romName);
            return $"{trimmedParameters}{space}{QuoteArgument(romName)}";
        }

        // General call - provide the full file path
        return $"{trimmedParameters}{space}{QuoteArgument(actualFilePath)}";
    }

    /// <summary>Quotes a command-line argument, escaping embedded quotes.</summary>
    internal static string QuoteArgument(string value)
    {
        return $"\"{value.Replace("\"", "\\\"", StringComparison.Ordinal)}\"";
    }
}
