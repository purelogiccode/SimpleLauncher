namespace SimpleLauncher.Avalonia.Updater.Services;

/// <summary>
///     Event arguments for extraction progress updates.
/// </summary>
internal class ExtractionProgressEventArgs : EventArgs
{
    /// <summary>
    ///     Gets or sets the human-readable status text describing the extraction progress.
    /// </summary>
    public string StatusText { get; set; } = "";
}