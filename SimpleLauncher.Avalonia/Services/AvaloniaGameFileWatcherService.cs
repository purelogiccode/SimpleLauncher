using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.FindCoverImage;
using SimpleLauncher.Core.Services.GameFileWatcher;

namespace SimpleLauncher.Avalonia.Services;

/// <summary>
///     Avalonia-friendly wrapper around the Core <see cref="GameFileWatcherService" />.
///     Starts watching every configured system's ROM folders and image folder and re-raises the
///     <see cref="GameFilesChanged" /> event (with the affected system name) so the main window can
///     refresh the library live — no WPF dependencies.
/// </summary>
internal class AvaloniaGameFileWatcherService : IDisposable
{
    private readonly ILogger _logger;
    private readonly GameFileWatcherService _watcher;
    private readonly string[] _imageExtensions;
    private bool _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AvaloniaGameFileWatcherService" /> class.
    /// </summary>
    /// <param name="watcher">The Core watcher service.</param>
    /// <param name="logger">The Serilog logger.</param>
    /// <param name="configuration">The application configuration (image extensions for cover watchers).</param>
    public AvaloniaGameFileWatcherService(GameFileWatcherService watcher, ILogger logger,
        IConfiguration? configuration = null)
    {
        _watcher = watcher;
        _logger = logger;
        _watcher.GameFilesChanged += OnGameFilesChanged;

        var configured = configuration?.GetSection("ImageExtensions").GetChildren()
            .Select(child => child.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!)
            .ToArray();
        _imageExtensions = configured is { Length: > 0 } ? configured : [".png", ".jpg", ".jpeg"];
    }

    /// <summary>
    ///     The debounce delay before <see cref="GameFilesChanged" /> is raised.
    /// </summary>
    public TimeSpan DebounceDelay
    {
        get => _watcher.DebounceDelay;
        set => _watcher.DebounceDelay = value;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;

        _disposed = true;
        _watcher.GameFilesChanged -= OnGameFilesChanged;
        _watcher.Dispose();
    }

    /// <summary>
    ///     Raised (on a thread-pool thread) when a file change is detected in any watched
    ///     folder. The string parameter is the affected system name.
    /// </summary>
    public event EventHandler<EventArgs<string>>? GameFilesChanged;

    /// <summary>
    ///     Starts watching the ROM and cover-image folders of every configured system. Stops any
    ///     previously monitored folders first.
    /// </summary>
    /// <param name="systems">The system configurations to watch.</param>
    public void StartWatchingForSystems(IEnumerable<SystemManagerConfig> systems)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Stop any previously monitored folders once, then add a watcher for every
        // configured system without resetting between systems — otherwise only the
        // last system's folders would remain monitored (see GameFileWatcherService.StartWatching).
        StopWatching();

        var systemManagerConfigs = systems.ToList();
        foreach (var system in systemManagerConfigs)
        {
            _watcher.StartWatching(system.SystemFolders, system.SystemName, system.FileFormatsToSearch, false);

            // Cover files are not ROMs: watch the image folder with the image extensions so a
            // cover dropped beside a newly copied game triggers the same live refresh.
            var imageFolder = FindCoverImageService.ResolveImageFolder(system.SystemName,
                system.SystemImageFolder ?? "");
            if (Directory.Exists(imageFolder))
                _watcher.StartWatching([imageFolder], system.SystemName, _imageExtensions, false);
        }

        _logger.Debug("[AvaloniaGameFileWatcherService] Started watching {Count} system(s)",
            systemManagerConfigs.Count);
    }

    /// <summary>
    ///     Stops watching all currently monitored folders.
    /// </summary>
    public void StopWatching()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _watcher.StopWatching();
    }

    private void OnGameFilesChanged(object? sender, EventArgs<string> e)
    {
        GameFilesChanged?.Invoke(this, e);
    }
}