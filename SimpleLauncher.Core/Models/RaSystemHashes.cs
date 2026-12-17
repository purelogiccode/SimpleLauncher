namespace SimpleLauncher.Core.Models;

/// <summary>
///     Represents the persisted RetroAchievements hash scan for a single system,
///     stored as a JSON file in the local application data folder.
/// </summary>
public class RaSystemHashes
{
    /// <summary>
    ///     Gets or sets the name of the system that was scanned.
    /// </summary>
    public string SystemName { get; set; } = "";

    /// <summary>
    ///     Gets or sets the UTC timestamp of when the hash scan completed.
    /// </summary>
    public DateTime ScannedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    ///     Gets or sets the number of game files that were present in the ROM path at scan time.
    ///     Used to skip re-hashing when the game count has not changed.
    /// </summary>
    public int FileCount { get; set; }

    /// <summary>
    ///     Gets or sets a fingerprint of the scanned input files (paths, sizes, last-write
    ///     times). Used together with <see cref="FileCount" /> so replacing or renaming a ROM
    ///     without changing the file count still triggers a rescan.
    /// </summary>
    public string InputFingerprint { get; set; } = "";

    /// <summary>
    ///     Gets or sets the version of the hash calculation logic used for this scan.
    ///     Bumped whenever the hashing behavior changes (e.g. extraction rules), so that
    ///     scans produced by older logic are recalculated automatically.
    /// </summary>
    public int HashVersion { get; set; }

    /// <summary>
    ///     Gets or sets the map of full game file paths to their RetroAchievements hash values.
    /// </summary>
    public IDictionary<string, string> Hashes { get; set; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}