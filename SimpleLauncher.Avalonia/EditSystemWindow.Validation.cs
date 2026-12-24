using SimpleLauncher.Avalonia.Services.SystemEditor;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SanitizeInputString;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
namespace SimpleLauncher.Avalonia;

internal partial class EditSystemWindow
{
    // ── Validation helpers (ported from EditSystemWindow.ValidateFields.cs) ──

    private void TrimInputValues(out string systemNameText, out string systemFolderText,
        out string systemImageFolderText,
        out string formatToSearchText, out string formatToLaunchText, out string emulator1NameText,
        out string emulator2NameText, out string emulator3NameText, out string emulator4NameText,
        out string emulator5NameText, out string emulator1LocationText, out string emulator2LocationText,
        out string emulator3LocationText, out string emulator4LocationText, out string emulator5LocationText,
        out string emulator1ParametersText, out string emulator2ParametersText, out string emulator3ParametersText,
        out string emulator4ParametersText, out string emulator5ParametersText)
    {
        systemNameText = SystemNameTextBox.Text?.Trim() ?? "";
        systemFolderText = SystemFolderTextBox.Text?.Trim() ?? "";
        systemImageFolderText = SystemImageFolderTextBox.Text?.Trim() ?? "";
        formatToSearchText = FormatToSearchTextBox.Text?.Trim() ?? "";
        formatToLaunchText = FormatToLaunchTextBox.Text?.Trim() ?? "";
        emulator1NameText = Emulator1NameTextBox.Text?.Trim() ?? "";
        emulator2NameText = Emulator2NameTextBox.Text?.Trim() ?? "";
        emulator3NameText = Emulator3NameTextBox.Text?.Trim() ?? "";
        emulator4NameText = Emulator4NameTextBox.Text?.Trim() ?? "";
        emulator5NameText = Emulator5NameTextBox.Text?.Trim() ?? "";
        emulator1LocationText = Emulator1PathTextBox.Text?.Trim() ?? "";
        emulator2LocationText = Emulator2PathTextBox.Text?.Trim() ?? "";
        emulator3LocationText = Emulator3PathTextBox.Text?.Trim() ?? "";
        emulator4LocationText = Emulator4PathTextBox.Text?.Trim() ?? "";
        emulator5LocationText = Emulator5PathTextBox.Text?.Trim() ?? "";
        // Normalize parameters on save: collapse stray line breaks and trim, so an
        // empty line pasted into the field can never be persisted (bug 67575).
        emulator1ParametersText = PathHelper.SanitizeParameterString(Emulator1ParametersTextBox.Text);
        emulator2ParametersText = PathHelper.SanitizeParameterString(Emulator2ParametersTextBox.Text);
        emulator3ParametersText = PathHelper.SanitizeParameterString(Emulator3ParametersTextBox.Text);
        emulator4ParametersText = PathHelper.SanitizeParameterString(Emulator4ParametersTextBox.Text);
        emulator5ParametersText = PathHelper.SanitizeParameterString(Emulator5ParametersTextBox.Text);
    }

    private void HandleValidationAlerts(SystemPathValidation validation)
    {
        SetFieldValidationState(SystemFolderTextBox, validation.IsSystemFolderValid);
        SetFieldValidationState(SystemImageFolderTextBox, validation.IsSystemImageFolderValid);
        SetFieldValidationState(Emulator1PathTextBox, validation.IsEmulator1LocationValid);
        SetFieldValidationState(Emulator2PathTextBox, validation.IsEmulator2LocationValid);
        SetFieldValidationState(Emulator3PathTextBox, validation.IsEmulator3LocationValid);
        SetFieldValidationState(Emulator4PathTextBox, validation.IsEmulator4LocationValid);
        SetFieldValidationState(Emulator5PathTextBox, validation.IsEmulator5LocationValid);
    }

    private async Task<bool> CheckPathsAsync(SystemPathValidation validation)
    {
        if (validation.AllValid) return false;

        await _messageBox.ShowAsync(UserDialogRequest.Error("Oneormorepathsorparameters", "Error", additionalMessageKeys: ["Pleasefixthemtoproceed"]));
        return true;
    }

    private async Task<bool> ValidateEmulator1NameAsync(string emulator1NameText)
    {
        if (!string.IsNullOrEmpty(emulator1NameText)) return false;

        await _messageBox.ShowAsync(UserDialogRequest.Error("Emulator1Nameisrequired", "Error", additionalMessageKeys: ["Pleasefixthisfield"]));
        return true;
    }

    private async Task<bool> ValidateEmulatorLocationAsync(string emulatorNameText, string emulatorLocationText,
        IEnumerable<string> formatsToSearch, int emulatorNumber)
    {
        if (string.IsNullOrEmpty(emulatorNameText)) return false;

        if (SystemEditorInput.RequiresEmulatorPath(formatsToSearch) &&
            string.IsNullOrWhiteSpace(emulatorLocationText))
        {
            await _messageBox.ShowAsync(UserDialogRequest.Warning(UserDialogText.Localized($"Emulator{emulatorNumber}pathisrequired"), UserDialogText.Localized("Warning")));
            return true;
        }

        return false;
    }

    private async Task<(bool IsFailed, List<string> Formats)> ValidateFormatToLaunchAsync(string formatToLaunchText,
        bool extractFileBeforeLaunch)
    {
        var result = SystemEditorInput.ValidateFormatsToLaunch(formatToLaunchText, extractFileBeforeLaunch);
        if (result.Failure == FormatValidationFailure.Required)
        {
            await _messageBox.ShowAsync(UserDialogRequest.Error("ExtensiontoLaunchAfterExtraction", "Error", additionalMessageKeys: ["Pleasefixthisfield"]));
            return (true, result.Formats);
        }

        return (false, result.Formats);
    }

    private async Task<(bool IsFailed, List<string> Formats)> ValidateFormatToSearchAsync(string formatToSearchText,
        bool extractFileBeforeLaunch)
    {
        var result = SystemEditorInput.ValidateFormatsToSearch(formatToSearchText, extractFileBeforeLaunch);
        if (result.Failure == FormatValidationFailure.Required)
        {
            await _messageBox.ShowAsync(UserDialogRequest.Error("ExtensiontoSearchintheSystemFolder", "Error", additionalMessageKeys: ["Pleasefixthisfield"]));
            return (true, result.Formats);
        }

        if (result.Failure == FormatValidationFailure.MustBeCompressed)
        {
            await _messageBox.ShowAsync(UserDialogRequest.Error("WhenExtractFileBeforeLaunch", "Error", additionalMessageKeys: ["Itwillnotacceptotherextensions"]));
            return (true, result.Formats);
        }

        return (false, result.Formats);
    }

    private async Task<(bool IsFailed, string FolderText)> ValidateSystemImageFolderAsync(string systemNameText,
        string systemImageFolderText)
    {
        var normalizedImageFolder =
            SystemEditorInput.NormalizeDefaultFolder(systemImageFolderText, "images", systemNameText);
        if (!string.Equals(normalizedImageFolder, systemImageFolderText, StringComparison.Ordinal))
        {
            systemImageFolderText = normalizedImageFolder;
            SystemImageFolderTextBox.Text = systemImageFolderText;
        }

        if (string.IsNullOrEmpty(systemImageFolderText))
        {
            await _messageBox.ShowAsync(UserDialogRequest.Error("SystemImageFoldercannotbeempty", "Error", additionalMessageKeys: ["Pleasefixthisfield"]));
            return (true, systemImageFolderText);
        }

        var resolvedImageFolder = PathHelper.ResolveRelativeToAppDirectory(systemImageFolderText);
        if (!string.IsNullOrEmpty(resolvedImageFolder) && !Directory.Exists(resolvedImageFolder))
        {
            // A path blocked by an existing file (for example an emulator executable pasted
            // into the folder field) can never become a folder. Treat it as user input
            // instead of letting Directory.CreateDirectory throw (bug 68909).
            if (PathHelper.IsPathBlockedByFile(resolvedImageFolder))
            {
                _logger.Information("The system image folder path is blocked by an existing file: {Path}",
                    resolvedImageFolder);
                await ShowFolderPathIsBlockedByFileAsync("SystemImageFolderpathisnotvalid",
                    "System Image Folder path is not valid or does not exist:", resolvedImageFolder);
                return (true, systemImageFolderText);
            }

            if (SanitizeInputSystemName.ContainsInvalidPathCharacters(resolvedImageFolder, out var invalidChars))
            {
                var invalidCharsStr = string.Join(", ", invalidChars.Select(static c => $"'{c}'"));
                await _messageBox.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("SystemFoldercontainsinvalid"), UserDialogText.Literal(invalidCharsStr), UserDialogText.Localized("PleaseRemoveTheseCharacters")], UserDialogText.Localized("Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
                return (true, systemImageFolderText);
            }

            try
            {
                Directory.CreateDirectory(resolvedImageFolder);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error creating the system image folder: {Path}", resolvedImageFolder);
                await _messageBox.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("SimpleLauncherfailedtocreatethe"), UserDialogText.Localized("GrantSimpleLauncheradministrative"), UserDialogText.Localized("Youcanalsotemporarilydisableyourantivirussoftware"), UserDialogText.Localized("EnsurethattheSimpleLauncherfolderislocatedinawritable")], UserDialogText.Localized("Info")));
                return (true, systemImageFolderText);
            }
        }

        return (false, systemImageFolderText);
    }

    private async Task<(bool IsFailed, string FolderText)> ValidateSystemFolderAsync(string systemNameText,
        string systemFolderText)
    {
        var normalizedSystemFolder =
            SystemEditorInput.NormalizeDefaultFolder(systemFolderText, "roms", systemNameText);
        if (!string.Equals(normalizedSystemFolder, systemFolderText, StringComparison.Ordinal))
        {
            systemFolderText = normalizedSystemFolder;
            SystemFolderTextBox.Text = systemFolderText;
        }

        if (string.IsNullOrEmpty(systemFolderText))
        {
            await _messageBox.ShowAsync(UserDialogRequest.Error("SystemFoldercannotbeempty", "Error", additionalMessageKeys: ["Pleasefixthisfield"]));
            return (true, systemFolderText);
        }

        var resolvedSystemFolder = PathHelper.ResolveRelativeToAppDirectory(systemFolderText);
        if (!string.IsNullOrEmpty(resolvedSystemFolder) && !Directory.Exists(resolvedSystemFolder))
        {
            // A path blocked by an existing file can never become a folder. Treat it as
            // user input instead of letting Directory.CreateDirectory throw (bug 68909).
            if (PathHelper.IsPathBlockedByFile(resolvedSystemFolder))
            {
                _logger.Information("The system folder path is blocked by an existing file: {Path}",
                    resolvedSystemFolder);
                await ShowFolderPathIsBlockedByFileAsync("SystemFolderpathisnotvalid",
                    "System Folder path is not valid or does not exist:", resolvedSystemFolder);
                return (true, systemFolderText);
            }

            if (SanitizeInputSystemName.ContainsInvalidPathCharacters(resolvedSystemFolder, out var invalidChars))
            {
                var invalidCharsStr = string.Join(", ", invalidChars.Select(static c => $"'{c}'"));
                await _messageBox.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("SystemFoldercontainsinvalid"), UserDialogText.Literal(invalidCharsStr), UserDialogText.Localized("PleaseRemoveTheseCharacters")], UserDialogText.Localized("Error"), MessageBoxButton.Ok, MessageBoxImage.Error));
                return (true, systemFolderText);
            }

            try
            {
                Directory.CreateDirectory(resolvedSystemFolder);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error creating the system folder: {Path}", resolvedSystemFolder);
                await _messageBox.ShowAsync(UserDialogRequest.Compose([UserDialogText.Localized("SimpleLauncherfailedtocreatethe"), UserDialogText.Localized("GrantSimpleLauncheradministrative"), UserDialogText.Localized("Youcanalsotemporarilydisableyourantivirussoftware"), UserDialogText.Localized("EnsurethattheSimpleLauncherfolderislocatedinawritable")], UserDialogText.Localized("Info")));
                return (true, systemFolderText);
            }
        }

        return (false, systemFolderText);
    }

    private async Task ShowFolderPathIsBlockedByFileAsync(string resourceKey, string fallbackMessage, string folderPath)
    {
        var messageTemplate = _localization.GetString(resourceKey, fallbackMessage);
        var title = _localization.GetString("Error", "Error");
        await _messageBox.ShowAsync(UserDialogRequest.Compose($"{messageTemplate}\n\n{folderPath}", title, MessageBoxButton.Ok, MessageBoxImage.Error));
    }

    private async Task<bool> ValidateSystemNameAsync(string systemNameText)
    {
        systemNameText = SanitizeInputSystemName.SanitizeFolderName(systemNameText);

        if (!string.IsNullOrEmpty(systemNameText)) return false;

        await _messageBox.ShowAsync(UserDialogRequest.Error("SystemNamecannotbeemptyor", "Error", additionalMessageKeys: ["Pleasefixthisfield"]));
        return true;
    }
}
