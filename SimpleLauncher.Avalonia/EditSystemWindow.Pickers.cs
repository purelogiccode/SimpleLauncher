using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Avalonia.Interactivity;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.SystemEditor;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.FileCopy;
namespace SimpleLauncher.Avalonia;

// XAML-generated event handlers are wired by the Avalonia XAML compiler; analysis of
// this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class EditSystemWindow
{
    // ── Folder / file pickers ─────────────────────────────────────────

    private async void ChooseSystemFolderAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await _filePicker.OpenFolderAsync("Please select the System Folder");
            if (!string.IsNullOrEmpty(folder))
            {
                SystemFolderTextBox.Text = folder;
                SetFieldValidationState(SystemFolderTextBox, true);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method ChooseSystemFolderAsync");
        }
    }

    private async void ChooseSystemImageFolderAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await _filePicker.OpenFolderAsync("Please select the System Image Folder");
            if (!string.IsNullOrEmpty(folder))
            {
                SystemImageFolderTextBox.Text = folder.Trim();
                SetFieldValidationState(SystemImageFolderTextBox, true);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method ChooseSystemImageFolderAsync");
        }
    }

    private void ChooseEmulator1Path(object sender, RoutedEventArgs e)
    {
        ChooseEmulatorPathAsync(Emulator1PathTextBox);
    }

    private void ChooseEmulator2Path(object sender, RoutedEventArgs e)
    {
        ChooseEmulatorPathAsync(Emulator2PathTextBox);
    }

    private void ChooseEmulator3Path(object sender, RoutedEventArgs e)
    {
        ChooseEmulatorPathAsync(Emulator3PathTextBox);
    }

    private void ChooseEmulator4Path(object sender, RoutedEventArgs e)
    {
        ChooseEmulatorPathAsync(Emulator4PathTextBox);
    }

    private void ChooseEmulator5Path(object sender, RoutedEventArgs e)
    {
        ChooseEmulatorPathAsync(Emulator5PathTextBox);
    }

    private async void ChooseEmulatorPathAsync(TextBox pathTextBox)
    {
        try
        {
            var path = await _filePicker.OpenFileAsync(
                "Select Emulator",
                ExecutableFileFilter.ForEmulator());
            if (!string.IsNullOrEmpty(path))
            {
                pathTextBox.Text = path;
                SetFieldValidationState(pathTextBox, true);
            }

            // Update the System Help panel (WPF ChooseEmulatorPathAsync parity)
            UpdateSystemHelp();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method ChooseEmulatorPathAsync");
        }
    }

    // ── System Help panel (WPF HelpUserTextBlock parity) ──────────────

    /// <summary>
    ///     Refreshes the right-side System Help panel from the name currently in
    ///     SystemNameTextBox (WPF UpdateHelpUserTextBlock parity).
    /// </summary>
    private void UpdateSystemHelp()
    {
        var systemName = SystemNameTextBox.Text?.Trim() ?? string.Empty;
        _helpUserService.UpdateHelpTextBlock(SystemHelpTextBlock, systemName);
    }

    /// <summary>
    ///     Clears the right-side System Help panel (WPF HelpUserTextBlock.Document.Blocks.Clear() parity).
    /// </summary>
    private void ClearSystemHelp()
    {
        SystemHelpTextBlock.Inlines?.Clear();
    }

    private void SystemNameTextBox_LostFocus(object? sender, RoutedEventArgs e)
    {
        // Update System Help when the user edits/renames the system name
        // (WPF SystemNameTextBox_LostFocus parity).
        UpdateSystemHelp();
    }

    private async void AddAdditionalFolder_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await _filePicker.OpenFolderAsync("Please select an additional System Folder");
            if (!string.IsNullOrEmpty(folder)) AdditionalFoldersListBox.Items.Add(folder);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method AddAdditionalFolder_Click");
        }
    }

    private void RemoveAdditionalFolder_Click(object sender, RoutedEventArgs e)
    {
        if (AdditionalFoldersListBox.SelectedItem is string selected) AdditionalFoldersListBox.Items.Remove(selected);
    }

    // ── System image picker + preview (ported from EditSystemWindow.xaml.cs) ──

    private async void ChooseSystemImageButton_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            var systemName = SystemNameTextBox.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(systemName))
            {
                await _messageBox.ShowAsync(UserDialogRequest.Info("SystemNameRequiredBeforeChoosingImage", "SystemNameRequired"));
                return;
            }

            var sourceFilePath = await _filePicker.OpenFileAsync(
                "Select System Image",
                "Image Files (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg");
            if (string.IsNullOrEmpty(sourceFilePath)) return;

            var extension = Path.GetExtension(sourceFilePath).ToLowerInvariant();
            if (extension is not (".png" or ".jpg" or ".jpeg"))
            {
                await _messageBox.ShowAsync(UserDialogRequest.Warning("InvalidImageFormat", "InvalidImageFormatTitle"));
                return;
            }

            var imagesSystemsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "images", "systems");
            try
            {
                if (!Directory.Exists(imagesSystemsDir)) Directory.CreateDirectory(imagesSystemsDir);

                var safeSystemName = GetSafeSystemFileName();
                var destFilePath =
                    SystemEditorInput.TryResolveSystemImagePath(imagesSystemsDir, safeSystemName, extension);
                if (destFilePath is null)
                {
                    _logger.Error(
                        "Refusing to copy system image outside the images directory for system name: {SystemName}",
                        systemName);
                    await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("FailedToCopySystemImage"), UserDialogText.Literal(" " + systemName)), UserDialogText.Localized("Error")));
                    return;
                }

                ClearSystemImagePreview(); // Release any file lock before overwriting

                const int maxRetries = 3;
                const int retryDelayMs = 500;
                for (var attempt = 1; attempt <= maxRetries; attempt++)
                {
                    try
                    {
                        // Temp file + rename instead of File.Copy: replacing the image also
                        // succeeds while a viewer merely has the old file open with delete
                        // sharing (bug 67779).
                        SafeFileCopy.CopyOverwrite(sourceFilePath, destFilePath);
                        break;
                    }
                    catch (IOException) when (attempt < maxRetries)
                    {
                        await Task.Delay(retryDelayMs * attempt);
                    }
                    catch (IOException ex)
                    {
                        // Expected user-environment condition (the destination is locked by another
                        // program, e.g. another running SimpleLauncher instance, an image viewer or
                        // the OS file manager preview): not a bug, keep it out of the bug report.
                        _logger.Information(ex,
                            "Could not copy the system image to '{DestFilePath}': the file is in use by another program. Ask the user to close the other program and retry",
                            destFilePath);
                        await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("FailedToCopySystemImage"), UserDialogText.Literal(" " + ex.Message)), UserDialogText.Localized("Error")));
                        return;
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        // Windows surfaces a denied replacement as ACCESS_DENIED when the
                        // destination is open without delete sharing (or is read-only):
                        // an expected user-environment condition, not a bug (bug 67779).
                        _logger.Information(ex,
                            "Could not copy the system image to '{DestFilePath}': access denied. The file is in use by another program or is not writable. Ask the user to close the other program and retry",
                            destFilePath);
                        await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("FailedToCopySystemImage"), UserDialogText.Literal(" " + ex.Message)), UserDialogText.Localized("Error")));
                        return;
                    }
                }

                UpdateSystemImagePreview();
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error copying system image");
                await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Concat(UserDialogText.Localized("FailedToCopySystemImage"), UserDialogText.Literal(" " + ex.Message)), UserDialogText.Localized("Error")));
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error copying system image");
        }
    }

    private void UpdateSystemImagePreview()
    {
        var systemName = SystemNameTextBox.Text?.Trim() ?? "";
        var imagesSystemsDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "images", "systems");
        string? imagePath = null;

        if (!string.IsNullOrEmpty(systemName))
        {
            var safeSystemName = GetSafeSystemFileName();
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg" })
            {
                var path = SystemEditorInput.TryResolveSystemImagePath(imagesSystemsDir, safeSystemName, ext);
                if (path is not null && File.Exists(path))
                {
                    imagePath = path;
                    break;
                }
            }
        }

        var defaultImagePath = Path.Combine(imagesSystemsDir, "default.png");
        imagePath ??= defaultImagePath;

        if (!File.Exists(imagePath))
        {
            ClearSystemImagePreview();
            return;
        }

        var preview = SystemImagePreviewLoader.TryLoad(imagePath, _logger);
        if (preview is null && !string.Equals(imagePath, defaultImagePath, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(defaultImagePath))
        {
            // Invalid/corrupt user image: show the bundled default instead of an empty preview.
            preview = SystemImagePreviewLoader.TryLoad(defaultImagePath, _logger);
        }

        // Dispose the previously decoded preview bitmap; Source = null alone leaked native memory
        // on every system selection/change.
        SystemImagePreview.Source = preview;
        _systemImagePreviewBitmap?.Dispose();
        _systemImagePreviewBitmap = preview;
    }

    /// <summary>
    ///     Clears the preview and disposes its native bitmap.
    /// </summary>
    private void ClearSystemImagePreview()
    {
        SystemImagePreview.Source = null;
        _systemImagePreviewBitmap?.Dispose();
        _systemImagePreviewBitmap = null;
    }

}
