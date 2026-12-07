namespace SimpleLauncher.Core.Services.FrontendImport;

/// <summary>
///     Shared path helpers for the frontend importers.
/// </summary>
internal static class FrontendImportPathHelper
{
    /// <summary>Expands a leading <c>~</c>; relative paths are left relative for the caller.</summary>
    /// <param name="path">The path from a frontend configuration file.</param>
    /// <returns>The path with the home directory expanded and host separators normalized.</returns>
    public static string ExpandHome(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return path;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.Equals(path, "~", StringComparison.Ordinal)) return home;
        if (path.StartsWith("~/", StringComparison.Ordinal) ||
            path.StartsWith("~\\", StringComparison.Ordinal))
            return Path.Combine(home, path[2..]);

        // Frontend XML files mix Windows and Unix separators; normalize for the host so
        // the same import works on Windows, Linux and macOS.
        return path
            .Replace('\\', Path.DirectorySeparatorChar)
            .Replace('/', Path.DirectorySeparatorChar);
    }
}
