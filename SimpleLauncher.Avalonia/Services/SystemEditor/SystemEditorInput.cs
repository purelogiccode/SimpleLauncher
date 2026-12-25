using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CheckPaths;

namespace SimpleLauncher.Avalonia.Services.SystemEditor;

/// <summary>
///     Pure input normalization and validation rules for the Edit System window.
///     Keeps path/format/emulator validation out of the window code-behind so the rules can be
///     unit-tested without constructing Avalonia controls or message-box dialogs.
/// </summary>
internal static class SystemEditorInput
{
    private static readonly char[] SplitSeparators = [',', '|', ';'];

    /// <summary>
    ///     Parses a comma/pipe/semicolon-separated list, trimming entries and dropping blanks.
    /// </summary>
    internal static List<string> ParseList(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        return text.Split(SplitSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }

    /// <summary>
    ///     Rewrites a relative path to use the <c>%BASEFOLDER%</c> token. Rooted paths and paths
    ///     that already use the token are only normalized for directory separators.
    /// </summary>
    internal static string MaybeAddBaseFolderPrefix(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;

        var normalizedPath = path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

        if (Path.IsPathRooted(normalizedPath) ||
            normalizedPath.StartsWith("%BASEFOLDER%", StringComparison.OrdinalIgnoreCase))
        {
            return normalizedPath;
        }

        var trimmedPath = normalizedPath.TrimStart('.', Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.Combine("%BASEFOLDER%", trimmedPath);
    }

    /// <summary>
    ///     Resolves blank or default-pattern folders (<c>./roms/Name</c> or
    ///     <c>%BASEFOLDER%/roms/Name</c>) to the persisted <c>%BASEFOLDER%</c> pattern.
    ///     Other values are returned unchanged.
    /// </summary>
    internal static string NormalizeDefaultFolder(string folderText, string relativeRoot, string systemName)
    {
        var defaultPattern = Path.Combine(".", relativeRoot, systemName);
        var prefixedDefaultPattern = Path.Combine("%BASEFOLDER%", relativeRoot, systemName);

        if (string.IsNullOrEmpty(folderText)
            || folderText.Equals(defaultPattern, StringComparison.OrdinalIgnoreCase)
            || folderText.Equals(prefixedDefaultPattern, StringComparison.OrdinalIgnoreCase))
        {
            return prefixedDefaultPattern;
        }

        return folderText;
    }

    /// <summary>
    ///     Validates the configured system/emulator paths and records which fields are invalid.
    ///     Blank fields are allowed here; required-field rules are checked separately.
    /// </summary>
    internal static SystemPathValidation ValidatePaths(string systemFolderText, string systemImageFolderText,
        string emulator1LocationText, string emulator2LocationText, string emulator3LocationText,
        string emulator4LocationText, string emulator5LocationText)
    {
        return new SystemPathValidation(
            IsSystemFolderValid: IsValidFolderPath(systemFolderText),
            IsSystemImageFolderValid: IsValidFolderPath(systemImageFolderText),
            IsEmulator1LocationValid: IsValidEmulatorPath(emulator1LocationText),
            IsEmulator2LocationValid: IsValidEmulatorPath(emulator2LocationText),
            IsEmulator3LocationValid: IsValidEmulatorPath(emulator3LocationText),
            IsEmulator4LocationValid: IsValidEmulatorPath(emulator4LocationText),
            IsEmulator5LocationValid: IsValidEmulatorPath(emulator5LocationText));
    }

    private static bool IsValidFolderPath(string value)
    {
        return string.IsNullOrWhiteSpace(value) || CheckPath.IsValidPath(value);
    }

    private static bool IsValidEmulatorPath(string value)
    {
        return string.IsNullOrWhiteSpace(value) || CheckPath.IsValidEmulatorExecutablePath(value);
    }

    /// <summary>
    ///     Returns true when an emulator executable path is required for the configured search
    ///     formats (shell-launchable formats such as exe/bat/lnk/url do not need one).
    /// </summary>
    internal static bool RequiresEmulatorPath(IEnumerable<string> formatsToSearch)
    {
        return !formatsToSearch.Any(static format =>
            format.Equals("bat", StringComparison.OrdinalIgnoreCase) ||
            format.Equals("exe", StringComparison.OrdinalIgnoreCase) ||
            format.Equals("lnk", StringComparison.OrdinalIgnoreCase) ||
            format.Equals("url", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Validates and parses the file formats-to-search field.
    /// </summary>
    internal static FormatValidationResult ValidateFormatsToSearch(string? formatToSearchText,
        bool extractFileBeforeLaunch)
    {
        var formats = ParseList(formatToSearchText);

        if (formats.Count == 0)
            return new FormatValidationResult(FormatValidationFailure.Required, formats);

        if (extractFileBeforeLaunch && !formats.All(static format =>
                format.Equals("zip", StringComparison.OrdinalIgnoreCase) ||
                format.Equals("7z", StringComparison.OrdinalIgnoreCase) ||
                format.Equals("rar", StringComparison.OrdinalIgnoreCase)))
        {
            return new FormatValidationResult(FormatValidationFailure.MustBeCompressed, formats);
        }

        return new FormatValidationResult(FormatValidationFailure.None, formats);
    }

    /// <summary>
    ///     Validates and parses the file formats-to-launch field.
    /// </summary>
    internal static FormatValidationResult ValidateFormatsToLaunch(string? formatToLaunchText,
        bool extractFileBeforeLaunch)
    {
        var formats = ParseList(formatToLaunchText);

        if (extractFileBeforeLaunch && formats.Count == 0)
            return new FormatValidationResult(FormatValidationFailure.Required, formats);

        return new FormatValidationResult(FormatValidationFailure.None, formats);
    }

    /// <summary>
    ///     Returns true when any configured emulator is MAME or DOSBox (name or executable path),
    ///     which is the requirement for enabling Group By Folder without a warning.
    /// </summary>
    internal static bool HasMameOrDosBoxEmulator(IEnumerable<EmulatorInput> emulators)
    {
        return emulators.Any(static emulator =>
            !string.IsNullOrEmpty(emulator.Name) && (
                emulator.Name.Contains("MAME", StringComparison.OrdinalIgnoreCase) ||
                emulator.Name.Contains("DOSBox", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(emulator.Location) && (
                    emulator.Location.Contains("mame.exe", StringComparison.OrdinalIgnoreCase) ||
                    emulator.Location.Contains("mame64.exe", StringComparison.OrdinalIgnoreCase) ||
                    emulator.Location.Contains("dosbox", StringComparison.OrdinalIgnoreCase)))));
    }

    /// <summary>
    ///     Builds the ordered emulator list from the five editor rows and reports the first
    ///     validation failure (missing required name or duplicate emulator name).
    /// </summary>
    internal static EmulatorBuildResult BuildEmulators(IReadOnlyList<EmulatorInput> inputs)
    {
        var emulators = new List<Emulator>();
        var emulatorNames = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];

            if (i == 0)
            {
                // Emulator 1 is optional; when its name is present it is required to be unique.
                if (string.IsNullOrEmpty(input.Name)) continue;
            }
            else
            {
                // Emulators 2-5 require a name only when a location or parameters are provided.
                if ((!string.IsNullOrEmpty(input.Location) || !string.IsNullOrEmpty(input.Parameters)) &&
                    string.IsNullOrEmpty(input.Name))
                {
                    return new EmulatorBuildResult([], EmulatorBuildFailure.NameRequired, i + 1, null);
                }

                if (string.IsNullOrEmpty(input.Name)) continue;
            }

            if (!emulatorNames.Add(input.Name))
            {
                return new EmulatorBuildResult([], EmulatorBuildFailure.DuplicateName, i + 1, input.Name);
            }

            emulators.Add(new Emulator
            {
                EmulatorName = input.Name,
                EmulatorLocation = input.Location,
                EmulatorParameters = input.Parameters,
                ReceiveANotificationOnEmulatorError = input.ReceiveNotification
            });
        }

        return new EmulatorBuildResult(emulators, EmulatorBuildFailure.None, 0, null);
    }

    /// <summary>
    ///     Resolves <c>images/systems/&lt;systemName&gt;&lt;ext&gt;</c> and returns
    ///     <see langword="null" /> when the resolved path would escape the images directory.
    /// </summary>
    internal static string? TryResolveSystemImagePath(string imagesSystemsDir, string safeSystemName, string extension)
    {
        var candidate = Path.GetFullPath(Path.Combine(imagesSystemsDir, $"{safeSystemName}{extension}"));
        var baseDirFull = Path.GetFullPath(imagesSystemsDir);
        var comparison = OperatingSystem.IsLinux()
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;
        if (!candidate.StartsWith(baseDirFull + Path.DirectorySeparatorChar, comparison))
            return null;

        return candidate;
    }
}

/// <summary>Path validation flags for the seven editable path fields.</summary>
internal sealed record SystemPathValidation(
    bool IsSystemFolderValid,
    bool IsSystemImageFolderValid,
    bool IsEmulator1LocationValid,
    bool IsEmulator2LocationValid,
    bool IsEmulator3LocationValid,
    bool IsEmulator4LocationValid,
    bool IsEmulator5LocationValid)
{
    internal bool AllValid =>
        IsSystemFolderValid && IsSystemImageFolderValid && IsEmulator1LocationValid && IsEmulator2LocationValid &&
        IsEmulator3LocationValid && IsEmulator4LocationValid && IsEmulator5LocationValid;
}

/// <summary>Failure categories for format-list validation.</summary>
internal enum FormatValidationFailure
{
    None,
    Required,
    MustBeCompressed
}

/// <summary>Parsed formats and the validation failure, if any.</summary>
internal sealed record FormatValidationResult(FormatValidationFailure Failure, List<string> Formats);

/// <summary>Values of one emulator row in the Edit System form.</summary>
internal sealed record EmulatorInput(string Name, string Location, string Parameters, bool ReceiveNotification);

/// <summary>Failure categories for building the emulator list.</summary>
internal enum EmulatorBuildFailure
{
    None,
    NameRequired,
    DuplicateName
}

/// <summary>Built emulators and the first validation failure, if any.</summary>
internal sealed record EmulatorBuildResult(
    IReadOnlyList<Emulator> Emulators,
    EmulatorBuildFailure Failure,
    int FailureEmulatorNumber,
    string? FailureEmulatorName);
