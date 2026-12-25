using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using SimpleLauncher.Avalonia.Services.SystemEditor;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Services.SanitizeInputString;
using CoreMessageBoxResult = SimpleLauncher.Core.Models.MessageBoxResult;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
namespace SimpleLauncher.Avalonia;

// XAML-generated event handlers are wired by the Avalonia XAML compiler; analysis of
// this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class EditSystemWindow
{
    // ── Save pipeline (ported from EditSystemWindow.SaveSystem.cs) ────

    private async void SaveSystemButton_ClickAsync(object sender, RoutedEventArgs e)
    {
        try
        {
            TrimInputValues(out var systemNameText, out var systemFolderText, out var systemImageFolderText,
                out var formatToSearchText, out var formatToLaunchText,
                out var emulator1NameText, out var emulator2NameText, out var emulator3NameText,
                out var emulator4NameText, out var emulator5NameText,
                out var emulator1LocationText, out var emulator2LocationText, out var emulator3LocationText,
                out var emulator4LocationText, out var emulator5LocationText,
                out var emulator1ParametersText, out var emulator2ParametersText, out var emulator3ParametersText,
                out var emulator4ParametersText, out var emulator5ParametersText);

            // Validate SystemName for invalid characters before sanitizing
            if (SanitizeInputSystemName.ContainsInvalidCharacters(systemNameText, out var invalidChars))
            {
                var invalidCharsStr = string.Join(", ", invalidChars.Select(static c => $"'{c}'"));
                await _messageBox.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("SystemNamecontainsinvalid"), UserDialogText.Literal(invalidCharsStr), UserDialogText.Localized("PleaseRemoveTheseCharacters")], UserDialogText.Localized("Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
                SystemNameTextBox.Foreground = Brushes.Red;
                return;
            }

            systemNameText = SanitizeInputSystemName.SanitizeFolderName(systemNameText);
            SystemNameTextBox.Text = systemNameText;

            // Collect all system folders
            var allSystemFolders = new List<string> { systemFolderText };
            allSystemFolders.AddRange(AdditionalFoldersListBox.Items.Cast<string>().Select(static f => f.Trim()));
            allSystemFolders = allSystemFolders.Where(static f => !string.IsNullOrWhiteSpace(f)).ToList();

            // Apply %BASEFOLDER% prefix to relative paths
            allSystemFolders = allSystemFolders.ConvertAll(SystemEditorInput.MaybeAddBaseFolderPrefix);
            systemImageFolderText = SystemEditorInput.MaybeAddBaseFolderPrefix(systemImageFolderText);
            emulator1LocationText = SystemEditorInput.MaybeAddBaseFolderPrefix(emulator1LocationText);
            emulator2LocationText = SystemEditorInput.MaybeAddBaseFolderPrefix(emulator2LocationText);
            emulator3LocationText = SystemEditorInput.MaybeAddBaseFolderPrefix(emulator3LocationText);
            emulator4LocationText = SystemEditorInput.MaybeAddBaseFolderPrefix(emulator4LocationText);
            emulator5LocationText = SystemEditorInput.MaybeAddBaseFolderPrefix(emulator5LocationText);

            // Update UI with processed values
            SystemFolderTextBox.Text = allSystemFolders.FirstOrDefault() ?? "";
            AdditionalFoldersListBox.Items.Clear();
            foreach (var folder in allSystemFolders.Skip(1)) AdditionalFoldersListBox.Items.Add(folder);

            SystemImageFolderTextBox.Text = systemImageFolderText;
            Emulator1PathTextBox.Text = emulator1LocationText;
            Emulator2PathTextBox.Text = emulator2LocationText;
            Emulator3PathTextBox.Text = emulator3LocationText;
            Emulator4PathTextBox.Text = emulator4LocationText;
            Emulator5PathTextBox.Text = emulator5LocationText;

            // Validate paths
            var firstFolder = allSystemFolders.FirstOrDefault() ?? "";
            var pathValidation = SystemEditorInput.ValidatePaths(firstFolder, systemImageFolderText,
                emulator1LocationText, emulator2LocationText, emulator3LocationText,
                emulator4LocationText, emulator5LocationText);

            HandleValidationAlerts(pathValidation);

            if (!pathValidation.IsSystemFolderValid || !pathValidation.IsSystemImageFolderValid) return;

            if (await ValidateSystemNameAsync(systemNameText)) return;

            // Refuse to save over another existing system (case-insensitive): the shared
            // database upsert would silently replace it. A case-only rename of the same
            // system stays allowed.
            if (_systems.Any(s => string.Equals(s.SystemName, systemNameText, StringComparison.OrdinalIgnoreCase)) &&
                !string.Equals(systemNameText, _originalSystemName, StringComparison.OrdinalIgnoreCase))
            {
                var messageTemplate = _localization.GetString("SystemNameAlreadyExists",
                    "A system named '{0}' already exists. Please choose a different name.");
                var title = _localization.GetString("SystemNameAlreadyInUse", "System Name Already In Use");
                await _messageBox.ShowAsync(UserDialogRequest.Compose(
                    string.Format(CultureInfo.CurrentCulture, messageTemplate, systemNameText), title, MessageBoxButton.Ok, MessageBoxImage.Error));
                return;
            }

            var systemFolderResult = await ValidateSystemFolderAsync(systemNameText, firstFolder);
            if (systemFolderResult.IsFailed) return;

            firstFolder = systemFolderResult.FolderText;
            if (allSystemFolders.Count > 0)
                allSystemFolders[0] = firstFolder;
            else
                allSystemFolders.Add(firstFolder);

            var imageFolderResult = await ValidateSystemImageFolderAsync(systemNameText, systemImageFolderText);
            if (imageFolderResult.IsFailed) return;

            systemImageFolderText = imageFolderResult.FolderText;

            var extractFileBeforeLaunch = ExtractFileBeforeLaunchComboBox.SelectedItem is ComboBoxItem extractItem
                                          && bool.TryParse(extractItem.Content?.ToString(), out var extractVal) &&
                                          extractVal;

            var groupByFolder = GroupByFolderComboBox.SelectedItem is ComboBoxItem groupItem
                                && string.Equals(groupItem.Content?.ToString(), "true",
                                    StringComparison.OrdinalIgnoreCase);
            var disableRecursiveSearch = DisableRecursiveSearchComboBox.SelectedItem is ComboBoxItem disableItem
                                         && string.Equals(disableItem.Content?.ToString(), "true",
                                             StringComparison.OrdinalIgnoreCase);

            var formatSearchResult = await ValidateFormatToSearchAsync(formatToSearchText, extractFileBeforeLaunch);
            if (formatSearchResult.IsFailed)
            {
                FormatToSearchTextBox.Foreground = Brushes.Red;
                return;
            }

            FormatToSearchTextBox.ClearValue(ForegroundProperty);

            var formatsToSearch = formatSearchResult.Formats;

            var formatLaunchResult = await ValidateFormatToLaunchAsync(formatToLaunchText, extractFileBeforeLaunch);
            if (formatLaunchResult.IsFailed) return;

            var formatsToLaunch = formatLaunchResult.Formats;

            if (await ValidateEmulator1NameAsync(emulator1NameText)) return;

            if (await ValidateEmulatorLocationAsync(emulator1NameText, emulator1LocationText, formatsToSearch, 1))
            {
                Emulator1PathTextBox.Foreground = Brushes.Red;
                return;
            }

            if (await ValidateEmulatorLocationAsync(emulator2NameText, emulator2LocationText, formatsToSearch, 2))
            {
                Emulator2PathTextBox.Foreground = Brushes.Red;
                return;
            }

            if (await ValidateEmulatorLocationAsync(emulator3NameText, emulator3LocationText, formatsToSearch, 3))
            {
                Emulator3PathTextBox.Foreground = Brushes.Red;
                return;
            }

            if (await ValidateEmulatorLocationAsync(emulator4NameText, emulator4LocationText, formatsToSearch, 4))
            {
                Emulator4PathTextBox.Foreground = Brushes.Red;
                return;
            }

            if (await ValidateEmulatorLocationAsync(emulator5NameText, emulator5LocationText, formatsToSearch, 5))
            {
                Emulator5PathTextBox.Foreground = Brushes.Red;
                return;
            }

            if (await CheckPathsAsync(pathValidation))
            {
                return;
            }

            bool receiveNotification1 =
                ReceiveANotificationOnEmulatorError1.SelectedItem is not ComboBoxItem { Content: not null } item1
                || string.Equals(item1.Content.ToString(), "true", StringComparison.Ordinal);
            bool receiveNotification2 =
                ReceiveANotificationOnEmulatorError2.SelectedItem is not ComboBoxItem { Content: not null } item2
                || string.Equals(item2.Content.ToString(), "true", StringComparison.Ordinal);
            bool receiveNotification3 =
                ReceiveANotificationOnEmulatorError3.SelectedItem is not ComboBoxItem { Content: not null } item3
                || string.Equals(item3.Content.ToString(), "true", StringComparison.Ordinal);
            bool receiveNotification4 =
                ReceiveANotificationOnEmulatorError4.SelectedItem is not ComboBoxItem { Content: not null } item4
                || string.Equals(item4.Content.ToString(), "true", StringComparison.Ordinal);
            bool receiveNotification5 =
                ReceiveANotificationOnEmulatorError5.SelectedItem is not ComboBoxItem { Content: not null } item5
                || string.Equals(item5.Content.ToString(), "true", StringComparison.Ordinal);

            var emulatorInputs = new[]
            {
                new EmulatorInput(emulator1NameText, emulator1LocationText, emulator1ParametersText,
                    receiveNotification1),
                new EmulatorInput(emulator2NameText, emulator2LocationText, emulator2ParametersText,
                    receiveNotification2),
                new EmulatorInput(emulator3NameText, emulator3LocationText, emulator3ParametersText,
                    receiveNotification3),
                new EmulatorInput(emulator4NameText, emulator4LocationText, emulator4ParametersText,
                    receiveNotification4),
                new EmulatorInput(emulator5NameText, emulator5LocationText, emulator5ParametersText,
                    receiveNotification5)
            };

            // Warn user if GroupByFolder is true with neither MAME nor DOSBox configured
            if (groupByFolder && !SystemEditorInput.HasMameOrDosBoxEmulator(emulatorInputs))
            {
                var result = await _messageBox.ShowDialogAsync(new UserDialogRequest("YouhaveenabledGroupFilesbyFolderbuthave", "ConfigurationWarning", MessageBoxButton.YesNo, MessageBoxImage.Warning));
                if (result == CoreMessageBoxResult.No) return;
            }

            var emulatorBuild = SystemEditorInput.BuildEmulators(emulatorInputs);
            if (emulatorBuild.Failure == EmulatorBuildFailure.NameRequired)
            {
                await _messageBox.ShowAsync(UserDialogRequest.Info(UserDialogText.Concat(UserDialogText.Localized("Emulator"), UserDialogText.Literal(" " + emulatorBuild.FailureEmulatorNumber + " "), UserDialogText.Localized("nameisrequiredbecauserelateddata")), UserDialogText.Localized("Info"), additionalMessageParts: [UserDialogText.Localized("Pleasefixthisfield")]));
                return;
            }

            if (emulatorBuild.Failure == EmulatorBuildFailure.DuplicateName)
            {
                await _messageBox.ShowAsync(UserDialogRequest.Info(UserDialogText.Concat(UserDialogText.Localized("Thename"), UserDialogText.Literal(" '" + emulatorBuild.FailureEmulatorName! + "' "), UserDialogText.Localized("isusedmultipletimes")), UserDialogText.Localized("Info")));
                return;
            }

            var emulators = emulatorBuild.Emulators.ToList();

            // Capture the old name before saving: LoadSystemsAsync/SelectedItem below raise
            // SelectionChanged, which overwrites _originalSystemName with the new name — so the
            // rename-migration check used to always see old == new and skip favorites/history.
            var originalSystemNameBeforeSave = _originalSystemName;
            var isUpdate = !string.IsNullOrEmpty(originalSystemNameBeforeSave)
                           && SystemNameDropdown.SelectedItem != null
                           && originalSystemNameBeforeSave.Equals(SystemNameDropdown.SelectedItem.ToString(),
                               StringComparison.OrdinalIgnoreCase);
            var originalSystemNameToUse = isUpdate ? originalSystemNameBeforeSave : systemNameText;

            var systemToSave = new SystemManagerConfig
            {
                SystemName = systemNameText,
                SystemFolders = allSystemFolders,
                SystemImageFolder = systemImageFolderText,
                FileFormatsToSearch = formatsToSearch.ToList(),
                ExtractFileBeforeLaunch = extractFileBeforeLaunch,
                GroupByFolder = groupByFolder,
                DisableRecursiveSearch = disableRecursiveSearch,
                FileFormatsToLaunch = formatsToLaunch.ToList(),
                Emulators = emulators
            };

            try
            {
                SaveSystemButton.IsEnabled = false;
                StatusTextBlock.Text = _localization.GetString("Savingsystem", "Saving system...");

                await _writer.SaveSystemAsync(systemToSave, originalSystemNameToUse);
                ConfigurationChanged = true;
                _systemManager.InvalidateCache();

                await LoadSystemsAsync();
                SystemNameDropdown.SelectedItem = systemNameText;
                await LoadSystemDetailsAsync(systemNameText);

                StatusTextBlock.Text = $"{_localization.GetString("Systemsaved", "System saved: ")}{systemNameText}";
                await _messageBox.ShowAsync(UserDialogRequest.Info("Systemsavedsuccessfully", "Info"));

                // Keep favorites and play history in sync when the system was renamed:
                // both store the system name as a plain string, so without this migration
                // favorites would point at a system that no longer exists.
                if (isUpdate && !string.Equals(originalSystemNameBeforeSave, systemNameText,
                        StringComparison.OrdinalIgnoreCase))
                {
                    var oldSystemName = originalSystemNameBeforeSave!;
                    try
                    {
                        await _favoritesManager.RenameSystemAsync(oldSystemName, systemNameText);
                        await _playHistoryManager.RenameSystemAsync(oldSystemName, systemNameText);
                        _logger.Information(
                            "System renamed from {OldSystemName} to {NewSystemName}. Favorites and play history migrated",
                            oldSystemName, systemNameText);
                    }
                    catch (Exception ex)
                    {
                        // The system itself was saved; a failed migration must not turn that
                        // into a save error (WPF parity). The stale entries are reconciled later.
                        _logger.Error(ex,
                            "System renamed from {OldSystemName} to {NewSystemName}, but favorites/play history migration failed",
                            oldSystemName, systemNameText);
                    }
                }

                // Create folders based on the resolved paths
                var resolvedSystemFolder =
                    PathHelper.ResolveRelativeToAppDirectory(allSystemFolders.FirstOrDefault() ?? "");
                var resolvedSystemImageFolder = PathHelper.ResolveRelativeToAppDirectory(systemImageFolderText);
                if (resolvedSystemFolder != null && resolvedSystemImageFolder != null)
                {
                    await CreateDefaultSystemFoldersService.CreateFoldersAsync(
                        systemNameText, resolvedSystemFolder, resolvedSystemImageFolder,
                        _configuration, _logger, _messageBox);
                }

                _originalSystemName = systemNameText;
            }
            catch (Exception ex) when (ex is InvalidOperationException ||
                                       _appDataStore.IsExpectedEnvironmentFailure(ex))
            {
                if (_appDataStore.IsExpectedEnvironmentFailure(ex))
                    _logger.Information(ex, "Could not save system configuration (expected environment condition)");
                await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Localized("FailedToSaveSystem"), UserDialogText.Localized("Error"), additionalMessageParts: [UserDialogText.Localized("CheckFilePermissions"), UserDialogText.Concat(UserDialogText.Localized("ErrorDetails"), UserDialogText.Literal(" " + (ex.InnerException?.Message ?? ex.Message)))]));
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Unexpected error during system save process");
                await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Localized("FailedToSaveSystem"), UserDialogText.Localized("Error"), additionalMessageParts: [UserDialogText.Localized("CheckFilePermissions"), UserDialogText.Concat(UserDialogText.Localized("ErrorDetails"), UserDialogText.Literal(" An unexpected error occurred."))]));
            }
            finally
            {
                SaveSystemButton.IsEnabled = true;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error saving system configuration");
        }
    }

}
