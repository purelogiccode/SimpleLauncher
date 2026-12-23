using SimpleLauncher.Avalonia.Services;

namespace SimpleLauncher.Avalonia.Composition;

/// <summary>
///     Parses command-line startup arguments shared by the application entry point and tests.
/// </summary>
internal static class StartupArguments
{
    /// <summary>
    ///     Extracts a language code from the "--language"/"-language"/"--language=" launch argument.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The requested language code, or <c>null</c> when none was supplied.</returns>
    internal static string? TryGetLanguageArg(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--language=", StringComparison.OrdinalIgnoreCase)) return arg["--language=".Length..];

            if (arg.Equals("--language", StringComparison.OrdinalIgnoreCase) ||
                arg.Equals("-language", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Length) return args[i + 1];
            }
        }

        return null;
    }

    /// <summary>
    ///     Resolves the startup language: an explicit --language launch argument wins when
    ///     it names a supported language, otherwise the configured language is used.
    /// </summary>
    /// <param name="args">The command-line arguments.</param>
    /// <param name="configuredLanguage">The saved configured language.</param>
    /// <returns>The language code to apply at startup.</returns>
    internal static string ResolveStartupLanguage(string[] args, string configuredLanguage)
    {
        var argLanguage = TryGetLanguageArg(args);
        if (string.IsNullOrWhiteSpace(argLanguage)) return configuredLanguage;

        var canonical = LocalizationService.AvailableLanguages.Keys
            .FirstOrDefault(code => string.Equals(code, argLanguage, StringComparison.OrdinalIgnoreCase));
        if (canonical is not null) return canonical;

        // Expected user input (e.g. --language zz): fall back to English.
        Log.Information("Unsupported language launch argument '{Language}'. Falling back to English", argLanguage);
        return "en";
    }
}
