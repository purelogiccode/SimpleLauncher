using System.Diagnostics.CodeAnalysis;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.SystemEditor;
using SimpleLauncher.Core.Models;
using CoreMessageBoxResult = SimpleLauncher.Core.Models.MessageBoxResult;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;
namespace SimpleLauncher.Avalonia;

// XAML-generated event handlers are wired by the Avalonia XAML compiler; analysis of
// this partial file alone cannot see those generated references.
[SuppressMessage("ReSharper", "UnusedMember.Local")]
[SuppressMessage("ReSharper", "UnusedParameter.Local")]
internal partial class EditSystemWindow
{
    // ── Help link (ported from EditSystemWindow.HelpLink_ClickAsync) ─────────

    private async void HelpLink_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            _playSoundEffects.PlayNotificationSound();
            var searchUrl = _configuration.GetValue<string>("WikiParametersUrl")
                            ?? "https://github.com/purelogiccode/SimpleLauncher/wiki/parameters/";
            // AV-15: config-controlled URL — validate the scheme and open via the
            // cross-platform launcher instead of assuming Windows shell-execute.
            if (!await ExternalLinkHelper.TryOpenUrlAsync(searchUrl, GetTopLevel(this)))
            {
                _logger.Error("Unable to open help URL: invalid or unreachable URL");
                await _messageBox.ShowAsync(UserDialogRequest.Error("Couldnotopenthelink", "Error"));
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method HelpLink_ClickAsync");
        }
    }

    // ── Suggest Parameters (ported from EditSystemWindow.SuggestParametersAsync) ──

    private async void SuggestEmulator1Parameters_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            await SuggestParametersAsync(Emulator1NameTextBox.Text, Emulator1PathTextBox.Text,
                Emulator1ParametersTextBox.Text);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method SuggestEmulator1Parameters_ClickAsync");
        }
    }

    private async void SuggestEmulator2Parameters_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            await SuggestParametersAsync(Emulator2NameTextBox.Text, Emulator2PathTextBox.Text,
                Emulator2ParametersTextBox.Text);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method SuggestEmulator2Parameters_ClickAsync");
        }
    }

    private async void SuggestEmulator3Parameters_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            await SuggestParametersAsync(Emulator3NameTextBox.Text, Emulator3PathTextBox.Text,
                Emulator3ParametersTextBox.Text);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method SuggestEmulator3Parameters_ClickAsync");
        }
    }

    private async void SuggestEmulator4Parameters_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            await SuggestParametersAsync(Emulator4NameTextBox.Text, Emulator4PathTextBox.Text,
                Emulator4ParametersTextBox.Text);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method SuggestEmulator4Parameters_ClickAsync");
        }
    }

    private async void SuggestEmulator5Parameters_ClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            await SuggestParametersAsync(Emulator5NameTextBox.Text, Emulator5PathTextBox.Text,
                Emulator5ParametersTextBox.Text);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method SuggestEmulator5Parameters_ClickAsync");
        }
    }

    private async Task SuggestParametersAsync(string? emulatorName, string? emulatorPath, string? currentParameters)
    {
        var successTitle = _localization.GetString("ParameterResolverSuccess", "Parameter Suggestion");
        var errorTitle = _localization.GetString("ParameterResolverError", "Error");
        var errorMessage =
            _localization.GetString("ErrorProcessingRequest", "There was an error processing your request.");
        var confirmMessage =
            _localization.GetString("ParameterResolverConfirmApply", "Do you want to apply this parameter?");

        if (string.IsNullOrWhiteSpace(emulatorName))
        {
            await _messageBox.ShowAsync(UserDialogRequest.Warning(
                UserDialogText.Literal(_localization.GetString("ParameterResolverEnterEmulatorName",
                    "Please enter an emulator name first.")),
                UserDialogText.Localized("Warning")));
            return;
        }

        if (string.IsNullOrWhiteSpace(SystemNameTextBox.Text))
        {
            await _messageBox.ShowAsync(UserDialogRequest.Warning(
                UserDialogText.Literal(_localization.GetString("ParameterResolverEnterSystemName",
                    "Please enter a system name first.")),
                UserDialogText.Localized("Warning")));
            return;
        }

        SetLoadingState(true,
            _localization.GetString("ParameterResolverLoading", "Resolving parameters, please wait..."));

        try
        {
            var request = new ParameterResolverRequest
            {
                SystemName = SystemNameTextBox.Text?.Trim() ?? "",
                SystemFolder = SystemFolderTextBox.Text?.Trim() ?? "",
                FileFormatsToSearch = SystemEditorInput.ParseList(FormatToSearchTextBox.Text),
                ExtractFileBeforeLaunch = ExtractFileBeforeLaunchComboBox.SelectedItem is ComboBoxItem extractItem
                                          && bool.TryParse(extractItem.Content?.ToString(), out var extractVal) &&
                                          extractVal,
                FileFormatsToLaunch = SystemEditorInput.ParseList(FormatToLaunchTextBox.Text),
                GroupByFolder = GroupByFolderComboBox.SelectedItem is ComboBoxItem groupItem
                                && string.Equals(groupItem.Content?.ToString(), "true",
                                    StringComparison.OrdinalIgnoreCase),
                DisableRecursiveSearch = DisableRecursiveSearchComboBox.SelectedItem is ComboBoxItem disableItem
                                         && string.Equals(disableItem.Content?.ToString(), "true",
                                             StringComparison.OrdinalIgnoreCase),
                EmulatorName = emulatorName.Trim(),
                EmulatorPath = emulatorPath?.Trim() ?? "",
                CurrentParameters = currentParameters?.Trim() ?? ""
            };

            var result = await _parameterResolver.ResolveParametersAsync(request);

            if (result.IsSuccess && result.Value is { } resolved)
            {
                var suggestedParam = resolved.SuggestedParameter;
                var explanation = resolved.Explanation;

                if (!string.IsNullOrWhiteSpace(suggestedParam) &&
                    suggestedParam.StartsWith("Explanation:", StringComparison.OrdinalIgnoreCase))
                {
                    var explanationFromParam = suggestedParam["Explanation:".Length..].Trim();
                    if (string.IsNullOrEmpty(explanation) ||
                        !explanation.Equals(explanationFromParam, StringComparison.OrdinalIgnoreCase))
                    {
                        explanation = explanationFromParam;
                    }

                    suggestedParam = "";
                }

                var dialogMessage = $"{confirmMessage}\n\n{suggestedParam}";
                if (!string.IsNullOrEmpty(explanation)) dialogMessage += $"\n\nExplanation: {explanation}";

                var applyResult = await _messageBox.ShowDialogAsync(UserDialogRequest.Compose(UserDialogText.Literal(dialogMessage), UserDialogText.Literal(successTitle), MessageBoxButton.YesNo, MessageBoxImage.Question)) == CoreMessageBoxResult.Yes;

                if (applyResult)
                {
                    var textBox = FindParametersTextBox(emulatorName);
                    if (textBox is not null)
                        textBox.Text = PathHelper.SanitizeParameterString(suggestedParam);
                }
            }
            else
            {
                await _messageBox.ShowAsync(UserDialogRequest.Compose(errorMessage, errorTitle, MessageBoxButton.Ok, MessageBoxImage.Error));
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error calling ParameterResolver API");
            await _messageBox.ShowAsync(UserDialogRequest.Compose(errorMessage, errorTitle, MessageBoxButton.Ok, MessageBoxImage.Error));
        }
        finally
        {
            SetLoadingState(false);
        }
    }

    private TextBox? FindParametersTextBox(string emulatorName)
    {
        if (string.Equals(emulatorName, Emulator1NameTextBox.Text, StringComparison.Ordinal))
            return Emulator1ParametersTextBox;
        if (string.Equals(emulatorName, Emulator2NameTextBox.Text, StringComparison.Ordinal))
            return Emulator2ParametersTextBox;
        if (string.Equals(emulatorName, Emulator3NameTextBox.Text, StringComparison.Ordinal))
            return Emulator3ParametersTextBox;
        if (string.Equals(emulatorName, Emulator4NameTextBox.Text, StringComparison.Ordinal))
            return Emulator4ParametersTextBox;
        if (string.Equals(emulatorName, Emulator5NameTextBox.Text, StringComparison.Ordinal))
            return Emulator5ParametersTextBox;

        return null;
    }

}
