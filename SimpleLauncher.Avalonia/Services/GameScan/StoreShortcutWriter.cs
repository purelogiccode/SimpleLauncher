using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Core.Services.SanitizeInputString;

using SimpleLauncher.Core.Services.FileSystem;
namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Writes platform-appropriate game shortcuts. Windows store games use <c>.url</c>/<c>.bat</c>;
///     Linux and macOS use <c>.url</c> for store protocols and <c>.sh</c> for direct commands
///     (native games, CrossOver bottles). The launcher handles both on Unix.
/// </summary>
internal static class StoreShortcutWriter
{
    /// <summary>Writes an Internet Shortcut (<c>.url</c>) for a store or application URL.</summary>
    public static async Task<string> WriteUrlAsync(string romsPath, string name, string url)
    {
        var path = ShortcutPath(romsPath, name, ".url");
        await AtomicFileWriter.WriteAllTextAsync(path, $"[InternetShortcut]\nURL={url}");
        return path;
    }

    /// <summary>
    ///     Writes an executable shell script that changes to <paramref name="workingDirectory" />
    ///     and launches <paramref name="command" />. The launcher runs it through <c>/bin/sh</c>,
    ///     so the execute bit is not required, but it is set for file managers.
    /// </summary>
    public static async Task<string> WriteShellAsync(string romsPath, string name, string? workingDirectory,
        IReadOnlyList<string> command)
    {
        var lines = new List<string> { "#!/bin/sh" };
        if (!string.IsNullOrWhiteSpace(workingDirectory))
            lines.Add($"cd -- {ShellQuote(workingDirectory)} || exit 1");
        lines.Add("exec " + string.Join(" ", command.Select(ShellQuote)));
        lines.Add("");

        var path = ShortcutPath(romsPath, name, ".sh");
        await AtomicFileWriter.WriteAllTextAsync(path, string.Join("\n", lines));
        TrySetExecutable(path);
        return path;
    }

    /// <summary>Writes a shell script from a raw command line such as a desktop entry's Exec value.</summary>
    public static async Task<string> WriteCommandLineAsync(string romsPath, string name, string? workingDirectory,
        string commandLine)
    {
        var parts = CommandLineSplitter.Split(commandLine)
            .Where(static part => !string.IsNullOrWhiteSpace(part))
            .ToList();
        if (parts.Count == 0) throw new InvalidOperationException("The launch command is empty.");
        return await WriteShellAsync(romsPath, name, workingDirectory, parts);
    }

    /// <summary>Formats a path as a <c>file://</c> URL that <c>open</c>/<c>xdg-open</c> accepts.</summary>
    public static string FileUrl(string path)
    {
        return new Uri(Path.GetFullPath(path)).AbsoluteUri;
    }

    /// <summary>Quotes one shell argument using POSIX single-quote rules.</summary>
    public static string ShellQuote(string value)
    {
        return "'" + (value ?? "").Replace("'", "'\\''") + "'";
    }

    private static string ShortcutPath(string romsPath, string name, string extension)
    {
        Directory.CreateDirectory(romsPath);
        var sanitized = SanitizeInputSystemName.SanitizeFolderName(StoreGameName.RemoveTrademarks(name));
        return Path.Combine(romsPath, $"{sanitized}{extension}");
    }

    private static void TrySetExecutable(string path)
    {
        if (OperatingSystem.IsWindows()) return;
        try
        {
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The launcher invokes /bin/sh explicitly, so the permission bit is cosmetic.
        }
    }
}
