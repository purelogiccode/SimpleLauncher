using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Models;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     Partial MainWindow implementing <see cref="ISystemSelectionHost" /> for system
///     selection coordination (WPF MainWindow.SystemSelectionHost.cs parity).
/// </summary>
internal partial class MainWindow : ISystemSelectionHost
{
    void ISystemSelectionHost.SetSystemComboBoxItems(IReadOnlyList<string> systemNames)
    {
        SystemComboBox.ItemsSource = systemNames;
    }

    string? ISystemSelectionHost.GetSelectedSystem()
    {
        return SystemComboBox.SelectedItem as string;
    }

    void ISystemSelectionHost.SetEmulatorComboBoxItems(IReadOnlyList<string> emulatorNames)
    {
        EmulatorComboBox.ItemsSource = emulatorNames;
        EmulatorComboBox.SelectedIndex = emulatorNames.Count > 0 ? 0 : -1;
    }

    async Task ISystemSelectionHost.NavigateToSystemAsync(string systemName)
    {
        // WPF parity: the top system-selection bar and the status bar come back once
        // a system is loaded (SystemSelectionOrchestratorService lines 170-171).
        TopSystemSelection.IsVisible = true;
        StatusBarArea.IsVisible = true;

        // Selecting a system always returns to the game browser — otherwise games
        // would load invisibly behind an open Favorites / History / Search section.
        await ShowSectionAsync(MainSection.None);
        await _viewModel.NavigateToSystemCommand.ExecuteAsync(systemName);
    }

    void ISystemSelectionHost.SetSystemInformation(IReadOnlyList<SystemInfoLine> lines)
    {
        // Selecting a system now shows its games immediately, so the configuration
        // summary is only stored here; the status-bar info button displays it.
        _viewModel.SetSystemInformation(lines);
    }

    void ISystemSelectionHost.RefreshSidebar()
    {
        _systemManagerService.InvalidateCache();
        PopulateSidebarFromSystemXml();
    }

    void ISystemSelectionHost.RestartFileWatcher()
    {
        // Watchers always follow the current configuration (an Edit System/Add System
        // reload must retarget them), but at startup the first system selection is the
        // point where they are needed at all. Before that the system-selection grid is
        // visible, so creating 80+ handles there only delays the first frame.
        _fileWatcher.StartWatchingForSystems(_systemManagerService.LoadSystems());

        // The all-system count scan is purely cosmetic; run it once, after the first
        // system (and its game list) is open, not while the grid is rendering.
        if (_systemCountsStarted) return;
        _systemCountsStarted = true;
        _ = RefreshSystemCountsInBackgroundAsync();
    }

    string ISystemSelectionHost.PlayTime
    {
        get => _viewModel.PlayTime;
        set => _viewModel.PlayTime = value;
    }

    bool ISystemSelectionHost.IsPlayTimeVisible
    {
        get => _viewModel.IsPlayTimeVisible;
        set => _viewModel.IsPlayTimeVisible = value;
    }

    string ISystemSelectionHost.MameSortOrder
    {
        get => _viewModel.MameSortOrder;
        set => _viewModel.SetMameSortOrder(value);
    }
}