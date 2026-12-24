namespace SimpleLauncher.Core.Services.UnifiedSettings;

/// <summary>
///     Classifies <c>settings.dat</c> without creating, moving or modifying it. A file
///     that exists but cannot be read right now (lock, sharing violation, I/O error) is
///     <see cref="Unreadable" />, never <see cref="Corrupt" />: treating a transient read
///     failure as corruption would quarantine or overwrite the user's settings.
/// </summary>
public enum DatabaseFileState
{
    /// <summary>The file does not exist.</summary>
    Missing,

    /// <summary>A readable settings database with a schema this build understands.</summary>
    Valid,

    /// <summary>A readable settings database written by a newer build.</summary>
    NewerSchema,

    /// <summary>The file exists but is not a settings database (quarantineable).</summary>
    Corrupt,

    /// <summary>The file exists but cannot be read right now (never quarantine).</summary>
    Unreadable
}
