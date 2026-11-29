namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Resolves the native and Flatpak data locations used by Linux and macOS storefronts.
///     Mirrors the roots used by OpenBoxGL, Polaris and Marquee.
/// </summary>
internal static class UnixGamePaths
{
    /// <summary>Gets the current user's home directory.</summary>
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Expands a leading <c>~</c> and normalizes separators.</summary>
    public static string ExpandHome(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        if (string.Equals(path, "~", StringComparison.Ordinal)) return Home;
        if (path.StartsWith("~/", StringComparison.Ordinal))
            return Path.Combine(Home, path[2..]);
        return path;
    }

    /// <summary>Returns the Steam installation roots that exist on this machine.</summary>
    public static IReadOnlyList<string> SteamRoots()
    {
        var candidates = new List<string>();
        if (OperatingSystem.IsMacOS())
        {
            candidates.Add(Path.Combine(Home, "Library", "Application Support", "Steam"));
        }
        else
        {
            candidates.Add(Path.Combine(Home, ".local", "share", "Steam"));
            candidates.Add(Path.Combine(Home, ".steam", "steam"));
            candidates.Add(Path.Combine(Home, ".steam", "root"));
            candidates.Add(Path.Combine(Home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"));
        }

        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("STEAM_ROOT")))
            candidates.Add(Environment.GetEnvironmentVariable("STEAM_ROOT")!);

        return candidates
            .Where(static path => !string.IsNullOrWhiteSpace(path) && Directory.Exists(path))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Returns Heroic configuration roots (native and Flatpak).</summary>
    public static IReadOnlyList<string> HeroicConfigRoots()
    {
        var candidates = new List<string>
        {
            Path.Combine(Home, ".config", "heroic"),
            Path.Combine(Home, ".var", "app", "com.heroicgameslauncher.hgl", "config", "heroic")
        };
        return candidates.Where(Directory.Exists).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Returns Lutris <c>pga.db</c> paths together with their install flavor.</summary>
    public static IReadOnlyList<LutrisDatabase> LutrisDatabasePaths()
    {
        var candidates = new List<LutrisDatabase>();
        var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdgDataHome))
        {
            var xdgPath = Path.Combine(xdgDataHome, "lutris", "pga.db");
            candidates.Add(new LutrisDatabase(xdgPath,
                xdgPath.StartsWith(Path.Combine(Home, ".var", "app", "net.lutris.Lutris"), StringComparison.Ordinal)));
        }

        candidates.Add(new LutrisDatabase(Path.Combine(Home, ".local", "share", "lutris", "pga.db"), false));
        candidates.Add(new LutrisDatabase(
            Path.Combine(Home, ".var", "app", "net.lutris.Lutris", "data", "lutris", "pga.db"), true));
        return candidates
            .Where(static candidate => File.Exists(candidate.Path))
            .DistinctBy(static candidate => candidate.Path, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Returns the directories that contain Linux <c>.desktop</c> entries.</summary>
    public static IReadOnlyList<string> DesktopApplicationRoots()
    {
        var roots = new List<string>();
        var xdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        roots.Add(!string.IsNullOrWhiteSpace(xdgDataHome)
            ? Path.Combine(xdgDataHome, "applications")
            : Path.Combine(Home, ".local", "share", "applications"));

        roots.Add("/usr/local/share/applications");
        roots.Add("/usr/share/applications");
        roots.Add("/var/lib/flatpak/exports/share/applications");
        roots.Add(Path.Combine(Home, ".local", "share", "flatpak", "exports", "share", "applications"));
        roots.Add("/var/lib/snapd/desktop/applications");

        return roots.Where(Directory.Exists).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Returns the directories that contain macOS application bundles.</summary>
    public static IReadOnlyList<string> MacApplicationRoots()
    {
        var roots = new List<string>
        {
            "/Applications",
            Path.Combine(Home, "Applications")
        };

        try
        {
            if (Directory.Exists("/Volumes"))
                roots.AddRange(Directory.GetDirectories("/Volumes")
                    .Select(volume => Path.Combine(volume, "Applications"))
                    .Where(Directory.Exists));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Expected: an unmounted external volume disappeared during enumeration.
        }

        return roots.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Returns true when a native executable is available on <c>PATH</c>.</summary>
    public static bool IsOnPath(string executableName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path)) return false;

        return path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(directory => Path.Combine(directory, executableName))
            .Any(File.Exists);
    }

    /// <summary>Returns true when a Flatpak application is installed for this user or system.</summary>
    public static bool IsFlatpakAppInstalled(string appId)
    {
        return Directory.Exists(Path.Combine(Home, ".var", "app", appId)) ||
               Directory.Exists(Path.Combine("/var/lib/flatpak/app", appId));
    }

    /// <summary>A Lutris library database and whether Lutris runs as a Flatpak.</summary>
    internal readonly record struct LutrisDatabase(string Path, bool IsFlatpak);
}
