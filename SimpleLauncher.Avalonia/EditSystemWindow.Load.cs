using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.SanitizeInputString;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
namespace SimpleLauncher.Avalonia;

// XAML-generated event handlers are wired by the Avalonia XAML compiler; analysis of
// this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class EditSystemWindow
{
    private async void Window_Opened(object? sender, EventArgs e)
    {
        try
        {
            await LoadSystemsAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error loading systems into Edit window");
        }
    }

    // ── Loading ───────────────────────────────────────────────────────

    private async Task LoadSystemsAsync()
    {
        SetLoadingState(true, _localization.GetString("Loadingsystems", "Loading systems..."));
        try
        {
            await Task.Yield();

            _systems = _systemManager.LoadSystems();

            // WPF parity: a system list that loads successfully but is empty is a normal
            // state — systems live in the SQLite database, not system.xml anymore. The
            // window stays open with an empty dropdown so the user can add the first
            // system through "Add New"; only a genuine load failure (exception) is an error.
            PopulateSystemNamesDropdown();

            if (!string.IsNullOrEmpty(_preSelectedSystemName)) SystemNameDropdown.SelectedItem = _preSelectedSystemName;
        }
        finally
        {
            // Closed on every path (including exceptions) so the overlay cannot stick.
            SetLoadingState(false);
        }
    }

    private void SetLoadingState(bool isLoading, string? message = null)
    {
        LoadingOverlay.IsVisible = isLoading;
        if (isLoading) LoadingText.Text = message ?? _localization.GetString("Loading", "Loading...");
    }

    /// <summary>
    ///     Applies the saved expander states (WPF EditSystemWindow.ApplyExpanderSettings parity).
    /// </summary>
    private void ApplyExpanderSettings()
    {
        AdditionalFoldersExpander.IsExpanded = _settings.AdditionalSystemFoldersExpanded;
        Emulator1Expander.IsExpanded = _settings.Emulator1Expanded;
        Emulator2Expander.IsExpanded = _settings.Emulator2Expanded;
        Emulator3Expander.IsExpanded = _settings.Emulator3Expanded;
        Emulator4Expander.IsExpanded = _settings.Emulator4Expanded;
        Emulator5Expander.IsExpanded = _settings.Emulator5Expanded;
    }

    private void EmergencyOverlayRelease_Click(object? sender, RoutedEventArgs e)
    {
        _playSoundEffects.PlayNotificationSound();
        LoadingOverlay.IsVisible = false;

        _logger.Debug("[Emergency] User forced overlay dismissal in EditSystemWindow");
    }

    private void PopulateSystemNamesDropdown()
    {
        var currentSelection = SystemNameDropdown.SelectedItem?.ToString();
        var names = _systems
            .Select(static s => s.SystemName)
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToList();

        // Always replace the ItemsSource. Returning early when the list is empty kept the
        // deleted system visible (and selectable) after the last system was removed.
        SystemNameDropdown.ItemsSource = names;

        if (names.Count == 0)
        {
            SystemNameDropdown.SelectedItem = null;
            ClearFieldsForNoSelection();
            DisableAllEditableFields();
            SaveSystemButton.IsEnabled = false;
            DeleteSystemButton.IsEnabled = false;
            StatusTextBlock.Text = _localization.GetString(
                "EditSystemWindow_Select_a_system_to_edit_or_click_Add_New",
                "Select a system to edit, or click Add New to create one.");
            return;
        }

        if (currentSelection != null && names.Contains(currentSelection))
            SystemNameDropdown.SelectedItem = currentSelection;
    }

    private async void SystemNameDropdown_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            var currentSelectedSystemName = SystemNameDropdown.SelectedItem?.ToString();
            _originalSystemName = currentSelectedSystemName;

            if (currentSelectedSystemName == null)
            {
                ClearFieldsForNoSelection();
                DisableAllEditableFields();
                SaveSystemButton.IsEnabled = false;
                DeleteSystemButton.IsEnabled = false;
                StatusTextBlock.Text = _localization.GetString(
                    "EditSystemWindow_Select_a_system_to_edit_or_click_Add_New",
                    "Select a system to edit, or click Add New to create one.");
                ClearSystemHelp();
            }
            else
            {
                await LoadSystemDetailsAsync(currentSelectedSystemName);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method SystemNameDropdown_SelectionChanged");
        }
    }

    private async Task LoadSystemDetailsAsync(string systemNameToLoad)
    {
        try
        {
            ClearAllEmulatorFields();
            EnableFields();
            SaveSystemButton.IsEnabled = true;
            DeleteSystemButton.IsEnabled = true;

            var selectedSystem = _systems.FirstOrDefault(x =>
                x.SystemName.Equals(systemNameToLoad, StringComparison.OrdinalIgnoreCase));

            if (selectedSystem != null)
            {
                SystemNameTextBox.Text = selectedSystem.SystemName;
                SystemNameTextBox.ClearValue(ForegroundProperty);
                StatusTextBlock.Text = $"{_localization.GetString("Editing", "Editing: ")}{selectedSystem.SystemName}";

                SystemFolderTextBox.Text = selectedSystem.PrimarySystemFolder ?? "";

                AdditionalFoldersListBox.Items.Clear();
                foreach (var folder in selectedSystem.SystemFolders.Skip(1)) AdditionalFoldersListBox.Items.Add(folder);

                SystemImageFolderTextBox.Text = selectedSystem.SystemImageFolder;

                FormatToSearchTextBox.Text = string.Join(", ", selectedSystem.FileFormatsToSearch);

                ExtractFileBeforeLaunchComboBox.SelectedItem = FindComboItem(ExtractFileBeforeLaunchComboBox,
                    selectedSystem.ExtractFileBeforeLaunch);
                GroupByFolderComboBox.SelectedItem = FindComboItem(GroupByFolderComboBox, selectedSystem.GroupByFolder);
                DisableRecursiveSearchComboBox.SelectedItem = FindComboItem(DisableRecursiveSearchComboBox,
                    selectedSystem.DisableRecursiveSearch);

                FormatToLaunchTextBox.Text = string.Join(", ", selectedSystem.FileFormatsToLaunch);

                var emulators = selectedSystem.Emulators;
                if (emulators != null)
                {
                    PopulateEmulatorFields(emulators.ElementAtOrDefault(0), Emulator1NameTextBox, Emulator1PathTextBox,
                        Emulator1ParametersTextBox, ReceiveANotificationOnEmulatorError1);
                    PopulateEmulatorFields(emulators.ElementAtOrDefault(1), Emulator2NameTextBox, Emulator2PathTextBox,
                        Emulator2ParametersTextBox, ReceiveANotificationOnEmulatorError2);
                    PopulateEmulatorFields(emulators.ElementAtOrDefault(2), Emulator3NameTextBox, Emulator3PathTextBox,
                        Emulator3ParametersTextBox, ReceiveANotificationOnEmulatorError3);
                    PopulateEmulatorFields(emulators.ElementAtOrDefault(3), Emulator4NameTextBox, Emulator4PathTextBox,
                        Emulator4ParametersTextBox, ReceiveANotificationOnEmulatorError4);
                    PopulateEmulatorFields(emulators.ElementAtOrDefault(4), Emulator5NameTextBox, Emulator5PathTextBox,
                        Emulator5ParametersTextBox, ReceiveANotificationOnEmulatorError5);
                }

                var resolvedSystemFolder = PathHelper.ResolveRelativeToAppDirectory(SystemFolderTextBox.Text);
                TryCreateDefaultFolder(resolvedSystemFolder, Path.Combine(".", "roms", GetSafeSystemFileName()));

                var resolvedSystemImageFolder = PathHelper.ResolveRelativeToAppDirectory(SystemImageFolderTextBox.Text);
                TryCreateDefaultFolder(resolvedSystemImageFolder, Path.Combine(".", "images", GetSafeSystemFileName()));

                UpdateSystemImagePreview();

                SetFieldValidationState(SystemFolderTextBox,
                    CheckPath.IsValidPath(SystemFolderTextBox.Text) ||
                    string.IsNullOrWhiteSpace(SystemFolderTextBox.Text));
                SetFieldValidationState(SystemImageFolderTextBox,
                    CheckPath.IsValidPath(SystemImageFolderTextBox.Text) ||
                    string.IsNullOrWhiteSpace(SystemImageFolderTextBox.Text));
                SetFieldValidationState(Emulator1PathTextBox,
                    string.IsNullOrWhiteSpace(Emulator1PathTextBox.Text) ||
                    CheckPath.IsValidPath(Emulator1PathTextBox.Text));
                SetFieldValidationState(Emulator2PathTextBox,
                    string.IsNullOrWhiteSpace(Emulator2PathTextBox.Text) ||
                    CheckPath.IsValidPath(Emulator2PathTextBox.Text));
                SetFieldValidationState(Emulator3PathTextBox,
                    string.IsNullOrWhiteSpace(Emulator3PathTextBox.Text) ||
                    CheckPath.IsValidPath(Emulator3PathTextBox.Text));
                SetFieldValidationState(Emulator4PathTextBox,
                    string.IsNullOrWhiteSpace(Emulator4PathTextBox.Text) ||
                    CheckPath.IsValidPath(Emulator4PathTextBox.Text));
                SetFieldValidationState(Emulator5PathTextBox,
                    string.IsNullOrWhiteSpace(Emulator5PathTextBox.Text) ||
                    CheckPath.IsValidPath(Emulator5PathTextBox.Text));

                // Update the System Help panel (WPF UpdateHelpUserTextBlock parity)
                UpdateSystemHelp();
            }
            else
            {
                await _messageBox.ShowAsync(UserDialogRequest.Warning("Selectedsystemnotfound", "Alert"));
                ClearFieldsForNoSelection();
                DisableAllEditableFields();
                SaveSystemButton.IsEnabled = false;
                DeleteSystemButton.IsEnabled = false;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method LoadSystemDetailsAsync");
        }
    }

    private static ComboBoxItem? FindComboItem(ComboBox combo, bool value)
    {
        var target = value ? "true" : "false";
        return combo.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item?.Content?.ToString(), target, StringComparison.Ordinal));
    }

    private static void PopulateEmulatorFields(Emulator? emulator, TextBox nameTextBox, TextBox pathTextBox,
        TextBox paramsTextBox, ComboBox notificationComboBox)
    {
        if (emulator == null) return;

        nameTextBox.Text = emulator.EmulatorName;
        pathTextBox.Text = emulator.EmulatorLocation;
        paramsTextBox.Text = emulator.EmulatorParameters;

        if (!string.IsNullOrEmpty(nameTextBox.Text))
        {
            var target = emulator.ReceiveANotificationOnEmulatorError ? "true" : "false";
            notificationComboBox.SelectedItem = notificationComboBox.Items.Cast<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(item?.Content?.ToString(), target, StringComparison.Ordinal));
        }
        else
        {
            notificationComboBox.SelectedItem = null;
        }
    }

    private void TryCreateDefaultFolder(string? resolvedCurrentPath, string defaultPatternPathWithSystemName)
    {
        var systemName = SystemNameTextBox.Text;
        if (string.IsNullOrEmpty(systemName)) return;

        var resolvedDefaultPatternPath = PathHelper.ResolveRelativeToAppDirectory(defaultPatternPathWithSystemName);
        if (string.IsNullOrEmpty(resolvedCurrentPath) ||
            !resolvedCurrentPath.Equals(resolvedDefaultPatternPath, StringComparison.OrdinalIgnoreCase) ||
            Directory.Exists(resolvedCurrentPath))
        {
            return;
        }

        // Defense in depth (AV-13): only ever auto-create folders inside the content base
        // directory (the app folder for portable builds, the per-user folder for read-only
        // packages), even if a crafted system name slipped into the default pattern.
        if (!PathHelper.IsPathContainedInBaseFolder(resolvedCurrentPath, PathHelper.BaseFolder))
        {
            _logger.Information(
                "Not auto-creating a folder outside the content base directory: {Path}", resolvedCurrentPath);
            return;
        }

        try
        {
            Directory.CreateDirectory(resolvedCurrentPath);
        }
        catch (Exception ex)
        {
            // Environment issue (permissions, read-only install folder), not a code bug.
            _logger.Information(ex, "Unable to create default folder: {Path}", resolvedCurrentPath);
        }
    }

    /// <summary>
    ///     Returns the system name sanitized for use as a file/folder name segment.
    ///     Prevents directory traversal (AV-13): raw <c>SystemNameTextBox.Text</c> must
    ///     never be passed to <c>Path.Combine</c>, since values like <c>../../evil</c>
    ///     or rooted paths would escape <c>images/systems</c> (and the default
    ///     <c>roms/</c> / <c>images/</c> patterns).
    /// </summary>
    private string GetSafeSystemFileName()
    {
        return SanitizeInputSystemName.SanitizeFolderName(SystemNameTextBox.Text?.Trim() ?? "");
    }
}
