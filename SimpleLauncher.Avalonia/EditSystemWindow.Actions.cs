using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using SimpleLauncher.Core.Models;
using CoreMessageBoxResult = SimpleLauncher.Core.Models.MessageBoxResult;
namespace SimpleLauncher.Avalonia;

// XAML-generated event handlers are wired by the Avalonia XAML compiler; analysis of
// this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class EditSystemWindow
{
    // ── Add / Delete / Close ──────────────────────────────────────────

    private async void AddSystemButton_ClickAsync(object sender, RoutedEventArgs e)
    {
        try
        {
            _playSoundEffects.PlayNotificationSound();
            _originalSystemName = null;

            EnableFields();
            ClearFields();
            SystemNameDropdown.SelectedItem = null;
            ClearFieldsForNoSelection();
            EnableFields();

            UpdateSystemImagePreview();
            ClearSystemHelp();

            SaveSystemButton.IsEnabled = true;
            DeleteSystemButton.IsEnabled = false;
            StatusTextBlock.Text =
                _localization.GetString("AddinganewsystemfillinthefieldsandclickSave",
                    "Adding a new system — fill in the fields and click Save.");

            await _messageBox.ShowAsync(UserDialogRequest.Info("Youcanaddanewsystem", "Info"));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in the method AddSystemButton_ClickAsync");
        }
    }

    private async void DeleteSystemButton_ClickAsync(object sender, RoutedEventArgs e)
    {
        string? selectedSystemName = null;
        try
        {
            ClearSystemHelp();

            if (SystemNameDropdown.SelectedItem == null)
            {
                await _messageBox.ShowAsync(UserDialogRequest.Warning("Pleaseselectasystemtodelete", "Warning"));
                return;
            }

            selectedSystemName = SystemNameDropdown.SelectedItem.ToString()!;

            var result = await _messageBox.ShowDialogAsync(UserDialogRequest.Question("Areyousureyouwanttodeletethis", "Confirmation"));
            if (result != CoreMessageBoxResult.Yes) return;

            await _writer.DeleteSystemAsync(selectedSystemName);
            ConfigurationChanged = true;
            _systemManager.InvalidateCache();
            _playSoundEffects.PlayNotificationSound();

            await LoadSystemsAsync();
            if (SystemNameDropdown.Items.Count == 0 || SystemNameDropdown.SelectedItem == null)
                PopulateSystemNamesDropdown();

            StatusTextBlock.Text =
                $"{_localization.GetString("Systemdeleted", "System deleted: ")}{selectedSystemName}";
            await _messageBox.ShowAsync(UserDialogRequest.Info(
                UserDialogText.Concat(UserDialogText.Localized("System"),
                    UserDialogText.Literal(" '" + selectedSystemName + "' "),
                    UserDialogText.Localized("hasbeendeleted")),
                UserDialogText.Localized("Info")));
        }
        catch (Exception ex)
        {
            if (_appDataStore.IsExpectedEnvironmentFailure(ex))
                _logger.Information(ex, "Could not delete system {SystemName}", selectedSystemName);
            else
                _logger.Error(ex, "Error in method DeleteSystemButton_ClickAsync");

            if (!string.IsNullOrEmpty(selectedSystemName))
            {
                await _messageBox.ShowAsync(UserDialogRequest.Error(
                    UserDialogText.Concat(UserDialogText.Localized("Couldnotdelete"),
                        UserDialogText.Literal(selectedSystemName)),
                    UserDialogText.Localized("Error")));
            }
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        // Save expander states (WPF EditSystem_Closing parity)
        _settings.AdditionalSystemFoldersExpanded = AdditionalFoldersExpander.IsExpanded;
        _settings.Emulator1Expanded = Emulator1Expander.IsExpanded;
        _settings.Emulator2Expanded = Emulator2Expander.IsExpanded;
        _settings.Emulator3Expanded = Emulator3Expander.IsExpanded;
        _settings.Emulator4Expanded = Emulator4Expander.IsExpanded;
        _settings.Emulator5Expanded = Emulator5Expander.IsExpanded;
        _ = _settings.SaveAsync();

        // Create a backup of the system configuration before closing:
        // settings.dat in the database path, system.xml in the legacy path.
        try
        {
            if (_appDataStore.IsValidDatabase())
            {
                var dbPath = _appDataStore.GetDatabasePath();
                var dbFolder = Path.GetDirectoryName(dbPath);
                if (dbFolder is not null && File.Exists(dbPath))
                {
                    var backupFileName = $"settings_backup{DateTime.Now:yyyyMMdd_HHmmss}.dat";
                    // VACUUM INTO: a plain File.Copy of a WAL database can omit the most
                    // recent transactions (the system write that just happened).
                    _appDataStore.BackupDatabase(Path.Combine(dbFolder, backupFileName));
                }

                return;
            }

            var appFolderPath = AppDomain.CurrentDomain.BaseDirectory;
            var sourceFilePath = Path.Combine(appFolderPath, "system.xml");
            if (!File.Exists(sourceFilePath)) return;

            var backupXmlFileName = $"system_backup{DateTime.Now:yyyyMMdd_HHmmss}.xml";
            File.Copy(sourceFilePath, Path.Combine(appFolderPath, backupXmlFileName), true);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method EditSystem_Closing");
        }
    }

    // ── Field state helpers ───────────────────────────────────────────

    private void EnableFields()
    {
        SetAllEditableFields(true);
    }

    private void DisableAllEditableFields()
    {
        SetAllEditableFields(false);
    }

    private void SetAllEditableFields(bool enabled)
    {
        SystemNameTextBox.IsEnabled = enabled;
        SystemFolderTextBox.IsEnabled = enabled;
        AdditionalFoldersListBox.IsEnabled = enabled;
        SystemImageFolderTextBox.IsEnabled = enabled;
        FormatToSearchTextBox.IsEnabled = enabled;
        FormatToLaunchTextBox.IsEnabled = enabled;
        ExtractFileBeforeLaunchComboBox.IsEnabled = enabled;
        GroupByFolderComboBox.IsEnabled = enabled;
        DisableRecursiveSearchComboBox.IsEnabled = enabled;

        foreach (var tb in new[]
                 {
                     Emulator1NameTextBox, Emulator1PathTextBox, Emulator1ParametersTextBox,
                     Emulator2NameTextBox, Emulator2PathTextBox, Emulator2ParametersTextBox,
                     Emulator3NameTextBox, Emulator3PathTextBox, Emulator3ParametersTextBox,
                     Emulator4NameTextBox, Emulator4PathTextBox, Emulator4ParametersTextBox,
                     Emulator5NameTextBox, Emulator5PathTextBox, Emulator5ParametersTextBox
                 })
        {
            tb.IsEnabled = enabled;
        }

        foreach (var combo in new[]
                 {
                     ReceiveANotificationOnEmulatorError1, ReceiveANotificationOnEmulatorError2,
                     ReceiveANotificationOnEmulatorError3, ReceiveANotificationOnEmulatorError4,
                     ReceiveANotificationOnEmulatorError5
                 })
        {
            combo.IsEnabled = enabled;
        }
    }

    private void ClearFields()
    {
        SystemNameTextBox.Text = "";
        SystemNameTextBox.ClearValue(ForegroundProperty);
        SystemFolderTextBox.Text = "";
        AdditionalFoldersListBox.Items.Clear();
        SystemImageFolderTextBox.Text = "";
        FormatToSearchTextBox.Text = "";
        FormatToLaunchTextBox.Text = "";
        ExtractFileBeforeLaunchComboBox.SelectedItem = null;
        GroupByFolderComboBox.SelectedItem = null;
        DisableRecursiveSearchComboBox.SelectedItem = null;

        ClearAllEmulatorFields();
    }

    private void ClearFieldsForNoSelection()
    {
        ClearFields();
    }

    private void ClearAllEmulatorFields()
    {
        ClearEmulator(Emulator1NameTextBox, Emulator1PathTextBox, Emulator1ParametersTextBox,
            ReceiveANotificationOnEmulatorError1);
        ClearEmulator(Emulator2NameTextBox, Emulator2PathTextBox, Emulator2ParametersTextBox,
            ReceiveANotificationOnEmulatorError2);
        ClearEmulator(Emulator3NameTextBox, Emulator3PathTextBox, Emulator3ParametersTextBox,
            ReceiveANotificationOnEmulatorError3);
        ClearEmulator(Emulator4NameTextBox, Emulator4PathTextBox, Emulator4ParametersTextBox,
            ReceiveANotificationOnEmulatorError4);
        ClearEmulator(Emulator5NameTextBox, Emulator5PathTextBox, Emulator5ParametersTextBox,
            ReceiveANotificationOnEmulatorError5);
    }

    private static void ClearEmulator(TextBox name, TextBox path, TextBox parameters, ComboBox notification)
    {
        name.Text = "";
        name.ClearValue(ForegroundProperty);
        path.Text = "";
        path.ClearValue(ForegroundProperty);
        parameters.Text = "";
        parameters.ClearValue(ForegroundProperty);
        notification.SelectedItem = null;
    }

    private static void SetFieldValidationState(TextBox control, bool isValid)
    {
        if (isValid)
            control.ClearValue(ForegroundProperty);
        else
            control.Foreground = Brushes.Red;
    }

}
