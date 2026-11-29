namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     Normalizes storefront game names the same way Playnite does before they become
///     shortcut file names. Some stores publish names with trademark symbols that would
///     otherwise end up in the ROMs folder and in the visible game title.
/// </summary>
internal static class StoreGameName
{
    /// <summary>
    ///     Removes the trademark, registered and copyright symbols and trims the result.
    /// </summary>
    /// <param name="name">The storefront name.</param>
    /// <returns>The normalized display name.</returns>
    public static string RemoveTrademarks(string? name)
    {
        return string.IsNullOrWhiteSpace(name)
            ? string.Empty
            : name.Replace("™", "").Replace("®", "").Replace("©", "").Trim();
    }
}
