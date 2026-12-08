namespace SimpleLauncher.Core.Services.FrontendImport;

/// <summary>
///     A frontend whose library can be imported into Simple Launcher.
/// </summary>
public enum FrontendImportSource
{
    /// <summary>LaunchBox / Big Box.</summary>
    LaunchBox,

    /// <summary>EmulationStation Desktop Edition (ES-DE).</summary>
    EsDe,

    /// <summary>Playnite.</summary>
    Playnite
}

/// <summary>
///     Options for reading another frontend's library.
/// </summary>
public sealed class FrontendImportOptions
{
    /// <summary>Gets the frontend being imported.</summary>
    public FrontendImportSource Source { get; init; }

    /// <summary>
    ///     Gets the frontend data folder selected by the user. For LaunchBox this is the
    ///     LaunchBox root (containing <c>Data</c>); for ES-DE it is the ES-DE configuration
    ///     folder or a ROM folder containing <c>gamelists</c>; for Playnite it is the
    ///     Playnite application-data folder or its <c>library</c> folder.
    /// </summary>
    public required string DataPath { get; init; }

    /// <summary>
    ///     Gets the optional ES-DE ROM root. When empty, the reader derives it from
    ///     <c>settings.xml</c> or the standard <c>gamelists</c> layout.
    /// </summary>
    public string? RomRoot { get; init; }

    /// <summary>Gets whether box-art files should be copied into Simple Launcher's image folders.</summary>
    public bool CopyCovers { get; init; } = true;

    /// <summary>Gets whether favorite flags should be imported.</summary>
    public bool ImportFavorites { get; init; } = true;

    /// <summary>Gets whether play counts, play time and last-played dates should be imported.</summary>
    public bool ImportPlayHistory { get; init; } = true;
}

/// <summary>
///     One game read from another frontend. This is a transport model: Simple Launcher
///     scans game folders at runtime, so only the ROM path and the user data (favorites /
///     play history) and cover art are persisted by the importer.
/// </summary>
public sealed class FrontendImportGame
{
    /// <summary>Gets the game title as shown by the source frontend.</summary>
    public required string Title { get; init; }

    /// <summary>Gets the absolute game file or folder path, or null when it cannot be resolved.</summary>
    public string? FilePath { get; init; }

    /// <summary>Gets whether <see cref="FilePath" /> points at a folder (a grouped game).</summary>
    public bool IsDirectory { get; init; }

    /// <summary>Gets the absolute cover-art path, or null when the source has no local art.</summary>
    public string? CoverPath { get; init; }

    /// <summary>Gets whether the game is a favorite in the source frontend.</summary>
    public bool IsFavorite { get; init; }

    /// <summary>Gets the imported play count.</summary>
    public int PlayCount { get; init; }

    /// <summary>Gets the imported total play time in seconds.</summary>
    public long PlayTimeSeconds { get; init; }

    /// <summary>Gets the last-played timestamp, or null when the source has none.</summary>
    public DateTime? LastPlayed { get; init; }

    /// <summary>Gets the source description (kept for future metadata work; not persisted yet).</summary>
    public string? Description { get; init; }

    /// <summary>Gets the source genre (kept for future metadata work; not persisted yet).</summary>
    public string? Genre { get; init; }

    /// <summary>Gets the source developer (kept for future metadata work; not persisted yet).</summary>
    public string? Developer { get; init; }

    /// <summary>Gets the source publisher (kept for future metadata work; not persisted yet).</summary>
    public string? Publisher { get; init; }

    /// <summary>Gets the source release date (kept for future metadata work; not persisted yet).</summary>
    public string? ReleaseDate { get; init; }
}

/// <summary>
///     One source platform/system and its games.
/// </summary>
public sealed class FrontendImportSystem
{
    /// <summary>Gets the source platform name (before mapping to a Simple Launcher system name).</summary>
    public required string SystemName { get; init; }

    /// <summary>
    ///     Gets the stable identifier the source frontend uses for the platform (for example
    ///     Playnite's specification id), or null when the source has none. Used to map a
    ///     platform the user renamed back to its canonical system.
    /// </summary>
    public string? SourceSystemId { get; init; }

    /// <summary>Gets the ROM folders derived from the game paths.</summary>
    public List<string> RomFolders { get; init; } = [];

    /// <summary>Gets the normalized file extensions found in this system (without the leading dot).</summary>
    public List<string> FileExtensions { get; init; } = [];

    /// <summary>Gets the games read for this system.</summary>
    public List<FrontendImportGame> Games { get; init; } = [];

    /// <summary>Gets the number of games in this system.</summary>
    public int GameCount => Games.Count;

    /// <summary>Gets the number of favorite games in this system.</summary>
    public int FavoriteCount => Games.Count(static game => game.IsFavorite);
}

/// <summary>
///     A read-only preview of another frontend's library.
/// </summary>
public sealed class FrontendImportPreview
{
    /// <summary>Gets the frontend that produced the preview.</summary>
    public FrontendImportSource Source { get; init; }

    /// <summary>Gets the data folder that was read.</summary>
    public required string DataPath { get; init; }

    /// <summary>Gets the systems found in the source library.</summary>
    public List<FrontendImportSystem> Systems { get; init; } = [];

    /// <summary>Gets non-fatal problems encountered while reading the library.</summary>
    public List<string> Warnings { get; init; } = [];

    /// <summary>Gets the total number of games across all systems.</summary>
    public int TotalGames => Systems.Sum(static system => system.GameCount);

    /// <summary>Gets the total number of favorite games across all systems.</summary>
    public int TotalFavorites => Systems.Sum(static system => system.FavoriteCount);
}

/// <summary>
///     Reads a frontend library into the neutral import model.
/// </summary>
public interface IFrontendImportReader
{
    /// <summary>Gets the frontend handled by this reader.</summary>
    FrontendImportSource Source { get; }

    /// <summary>
    ///     Reads the library and returns a preview. Implementations must not modify the
    ///     source frontend or the Simple Launcher configuration.
    /// </summary>
    /// <param name="options">The import options and selected data folder.</param>
    /// <param name="cancellationToken">Token used to cancel the read.</param>
    /// <returns>The library preview.</returns>
    Task<FrontendImportPreview> ReadAsync(FrontendImportOptions options,
        CancellationToken cancellationToken = default);
}
