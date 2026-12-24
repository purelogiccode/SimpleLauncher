using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Services.SettingsManager;

namespace SimpleLauncher.Avalonia.Services.ContextMenus;

/// <summary>
///     Coordinates game context-menu context building and Avalonia-only actions (details,
///     clipboard, reveal in folder, edit system) so <c>MainWindow</c> stays focused on layout
///     and window lifecycle.
/// </summary>
internal sealed class GameContextMenuCoordinator
{
    private readonly AvaloniaContextMenuService _contextMenuService;
    private readonly IServiceProvider _serviceProvider;
    private readonly SystemManagerService _systemManagerService;
    private readonly MainViewModel _viewModel;
    private readonly LocalizationService _localization;
    private readonly ILogger _logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="GameContextMenuCoordinator" /> class.
    /// </summary>
    /// <param name="contextMenuService">The menu builder/display service.</param>
    /// <param name="serviceProvider">The service provider used for settings/favorites/window factories.</param>
    /// <param name="systemManagerService">The loaded system configuration source.</param>
    /// <param name="viewModel">The main view model passed to menu actions.</param>
    /// <param name="localization">The localization service for menu fallback strings.</param>
    /// <param name="logger">The logger instance.</param>
    public GameContextMenuCoordinator(AvaloniaContextMenuService contextMenuService,
        IServiceProvider serviceProvider, SystemManagerService systemManagerService, MainViewModel viewModel,
        LocalizationService localization, ILogger logger)
    {
        _contextMenuService = contextMenuService;
        _serviceProvider = serviceProvider;
        _systemManagerService = systemManagerService;
        _viewModel = viewModel;
        _localization = localization;
        _logger = logger;
    }

    /// <summary>
    ///     Builds and opens the context menu for a game card at the given placement target.
    /// </summary>
    /// <param name="ownerWindow">The window that owns dialogs opened from the menu.</param>
    /// <param name="game">The game card the menu was opened for.</param>
    /// <param name="placementTarget">The control to anchor the menu to.</param>
    /// <param name="showToast">Callback used to surface toast notifications.</param>
    /// <param name="refreshAfterSystemChange">Callback to refresh the library after Edit System closes.</param>
    public void ShowGameContextMenu(Window ownerWindow, GameCardViewModel game, Control placementTarget,
        Action<string, string> showToast, Func<Task> refreshAfterSystemChange)
    {
        var context = BuildContext(ownerWindow, game.FilePath, game.SystemName, game);
        _contextMenuService.ShowContextMenu(context, placementTarget,
            BuildExtraCallbacks(ownerWindow, showToast, refreshAfterSystemChange));
    }

    /// <summary>Builds the WPF-parity right-click context for a game file.</summary>
    /// <param name="ownerWindow">The window that owns dialogs opened from the menu.</param>
    /// <param name="filePath">The full game file path.</param>
    /// <param name="systemName">The game's system name.</param>
    /// <param name="card">The source card when available.</param>
    /// <param name="fileNameWithExtensionOverride">Optional stored file-name override (favorites).</param>
    /// <param name="onFavoriteRemoved">Optional callback invoked after a favorite is removed.</param>
    /// <returns>The context populated with game data and services.</returns>
    public AvaloniaRightClickContext BuildContext(Window ownerWindow, string filePath, string systemName,
        GameCardViewModel? card = null, string? fileNameWithExtensionOverride = null,
        Action? onFavoriteRemoved = null)
    {
        var sp = _serviceProvider;
        var fileNameWithExtension = fileNameWithExtensionOverride ?? Path.GetFileName(filePath);
        var safeFilePath = filePath ?? "";
        // Group-by-folder cards pass a directory; their FileName already has the folder
        // name (dots included), while GetFileNameWithoutExtension would truncate it.
        var fileNameWithoutExtension = card?.FileName ?? Path.GetFileNameWithoutExtension(safeFilePath);
        return new AvaloniaRightClickContext(
            safeFilePath,
            fileNameWithExtension,
            fileNameWithoutExtension,
            systemName,
            _systemManagerService,
            sp.GetRequiredService<SettingsManagerService>(),
            sp.GetRequiredService<FavoritesManager>(),
            ownerWindow,
            _viewModel,
            card,
            onFavoriteRemoved);
    }

    private GameContextMenuCallbacks BuildExtraCallbacks(Window ownerWindow,
        Action<string, string> showToast, Func<Task> refreshAfterSystemChange)
    {
        return new GameContextMenuCallbacks(_logger)
        {
            OnShowDetails = g => OpenGameDetail(ownerWindow, g),
            OnCopyPath = g =>
            {
                _ = CopyToClipboardAsync(ownerWindow, g.FilePath);
                showToast(_localization.GetString("Context.Copied"), g.FilePath);
            },
            OnCopyName = g =>
            {
                var fileName = Path.GetFileName(g.FilePath);
                _ = CopyToClipboardAsync(ownerWindow, fileName);
                showToast(_localization.GetString("Context.Copied"), fileName);
            },
            OnShowInFolder = g => _ = ShowGameInFolderAsync(ownerWindow, g, showToast),
            OnEditSystem = g => _ = OpenEditSystemForGameAsync(ownerWindow, g, refreshAfterSystemChange)
        };
    }

    private async Task ShowGameInFolderAsync(Window ownerWindow, GameCardViewModel game,
        Action<string, string> showToast)
    {
        var directory = Path.GetDirectoryName(game.FilePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            showToast(_localization.GetString("Context.ShowInFolder", "Show in Folder"),
                _localization.GetString("Foldernotfound", "Folder not found."));
            return;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                // AV-14: FilePath originates from scanned game files and may contain
                // double quotes. Strip quoting/control characters so a crafted path
                // cannot break out of the /select:"..." argument and inject extra
                // explorer.exe arguments.
                var sanitizedPath = (game.FilePath ?? "")
                    .Replace("\"", "", StringComparison.Ordinal)
                    .Replace("\r", "", StringComparison.Ordinal)
                    .Replace("\n", "", StringComparison.Ordinal);
                if (string.IsNullOrWhiteSpace(sanitizedPath))
                {
                    showToast(_localization.GetString("Context.ShowInFolder", "Show in Folder"),
                        _localization.GetString("Foldernotfound", "Folder not found."));
                    return;
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{sanitizedPath}\"",
                    UseShellExecute = true
                });
            }
            else if (TopLevel.GetTopLevel(ownerWindow)?.Launcher is { } launcher)
            {
                await launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(directory));
            }
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to show game in folder: {Path}", game.FilePath);
            showToast(_localization.GetString("Context.ShowInFolder", "Show in Folder"),
                _localization.GetString("Couldnotopenthefolder", "Could not open the folder."));
        }
    }

    private async Task OpenEditSystemForGameAsync(Window ownerWindow, GameCardViewModel game,
        Func<Task> refreshAfterSystemChange)
    {
        try
        {
            if (string.IsNullOrEmpty(game.SystemName)) return;

            var factory = _serviceProvider.GetRequiredService<Func<string?, EditSystemWindow>>();
            var editWindow = factory(game.SystemName);
            await editWindow.ShowDialog(ownerWindow);

            // The edited system may have been renamed/deleted - refresh and return to the
            // system selection view.
            await refreshAfterSystemChange();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method OpenEditSystemForGame");
        }
    }

    private async Task CopyToClipboardAsync(Window ownerWindow, string text)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(ownerWindow)?.Clipboard;
            if (clipboard is null) return;

            var dataTransfer = new DataTransfer();
            dataTransfer.Add(DataTransferItem.CreateText(text));
            await clipboard.SetDataAsync(dataTransfer);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Failed to copy text to clipboard");
        }
    }

    private void OpenGameDetail(Window ownerWindow, GameCardViewModel game)
    {
        // GameDetailWindow takes per-game constructor arguments (game + main VM),
        // so it is created manually - DI cannot resolve it. Sync signature required by
        // the Action delegate; faults are observed via continuation (AV-07).
        var window = new GameDetailWindow(game, _viewModel, _serviceProvider, _logger);
        window.ShowDialog(ownerWindow).ContinueWith(t =>
        {
            if (t.IsFaulted) _logger.Error(t.Exception, "Error in GameDetail dialog");
        }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }
}
