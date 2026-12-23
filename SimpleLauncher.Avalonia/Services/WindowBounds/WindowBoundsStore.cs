using System.Text.Json;
using SimpleLauncher.Core.Services.FileSystem;
using SimpleLauncher.Diagnostics;

namespace SimpleLauncher.Avalonia.Services.WindowBounds;

/// <summary>
///     Serializable window geometry and state persisted between application sessions.
/// </summary>
internal sealed class WindowBoundsData
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public string? State { get; set; }
}

/// <summary>
///     Loads and atomically saves the main window bounds file. Failures are logged at Debug
///     and treated as absent bounds so a stale or corrupt file can never prevent startup.
/// </summary>
internal sealed class WindowBoundsStore
{
    private static readonly string DefaultBoundsFilePath = Path.Combine(
        AppDataPaths.SimpleLauncherDataFolder, "window_bounds_avalonia.json");

    private readonly string _filePath;
    private readonly ILogger? _logger;

    /// <summary>Initializes the store at the per-user SimpleLauncher data path.</summary>
    /// <param name="logger">The logger used for read/write diagnostics.</param>
    public WindowBoundsStore(ILogger logger) : this(DefaultBoundsFilePath, logger)
    {
    }

    /// <summary>Test seam: initializes the store at an explicit bounds file path.</summary>
    internal WindowBoundsStore(string filePath, ILogger? logger = null)
    {
        _filePath = filePath;
        _logger = logger;
    }

    /// <summary>Loads the saved bounds, or null when the file is missing or unreadable.</summary>
    public WindowBoundsData? Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return null;
            return JsonSerializer.Deserialize<WindowBoundsData>(File.ReadAllText(_filePath));
        }
        catch (Exception ex)
        {
            _logger?.Debug(ex, "Failed to restore window bounds");
            return null;
        }
    }

    /// <summary>Atomically saves the supplied bounds, creating the parent directory if needed.</summary>
    public void Save(WindowBoundsData data)
    {
        try
        {
            AtomicFileWriter.WriteAllText(_filePath, JsonSerializer.Serialize(data));
        }
        catch (Exception ex)
        {
            _logger?.Debug(ex, "Failed to save window bounds");
        }
    }
}
