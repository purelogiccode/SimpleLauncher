using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.SystemEditor;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Services.CheckPaths;
using SimpleLauncher.Core.Services.FileCopy;
using SimpleLauncher.Core.Services.PlaySound;
using SimpleLauncher.Core.Services.SanitizeInputString;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.UnifiedSettings;
using CoreMessageBoxResult = SimpleLauncher.Core.Models.MessageBoxResult;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     Window for adding, editing, and deleting emulator system configurations (Expert Mode).
///     Avalonia port of SimpleLauncher's EditSystemWindow — same validation pipeline and save semantics,
///     but saves/deletes through Core's SystemConfigurationWriterService and reads through
///     the new SystemManagerService. No MahApps; OpenEmu-themed.
/// </summary>
internal partial class EditSystemWindow : Window
{
    private readonly IAppDataStore _appDataStore;
    private readonly IConfiguration _configuration;
    private readonly FavoritesManager _favoritesManager;
    private readonly IFilePickerService _filePicker;
    private readonly AvaloniaHelpUserService _helpUserService;
    private readonly LocalizationService _localization;
    private readonly ILogger _logger;
    private readonly IMessageBoxLibraryService _messageBox;
    private readonly IParameterResolverService _parameterResolver;
    private readonly PlayHistoryManager _playHistoryManager;

    private readonly PlaySoundEffects _playSoundEffects;
    private readonly string? _preSelectedSystemName;
    private readonly SystemManagerService _systemManager;
    private readonly SettingsManagerService _settings;
    private readonly ISystemConfigurationWriterService _writer;
    private string? _originalSystemName;
    private Bitmap? _systemImagePreviewBitmap;

    private List<SystemManagerConfig> _systems = [];

    public EditSystemWindow(
        PlaySoundEffects playSoundEffects,
        IConfiguration configuration,
        IMessageBoxLibraryService messageBox,
        ILogger logger,
        ISystemConfigurationWriterService writer,
        SystemManagerService systemManager,
        IFilePickerService filePicker,
        FavoritesManager favoritesManager,
        PlayHistoryManager playHistoryManager,
        IParameterResolverService parameterResolver,
        AvaloniaHelpUserService helpUserService,
        LocalizationService localization,
        SettingsManagerService settings,
        string? preSelectedSystemName = null,
        IAppDataStore? appDataStore = null)
    {
        InitializeComponent();
        DataContext = this;

        _playSoundEffects = playSoundEffects;
        _appDataStore = appDataStore ?? new UnifiedSettingsDatabaseStore();
        _configuration = configuration;
        _messageBox = messageBox;
        _logger = logger;
        _writer = writer;
        _systemManager = systemManager;
        _filePicker = filePicker;
        _favoritesManager = favoritesManager;
        _playHistoryManager = playHistoryManager;
        _parameterResolver = parameterResolver;
        _helpUserService = helpUserService;
        _localization = localization;
        _settings = settings;
        _preSelectedSystemName = preSelectedSystemName;

        SaveSystemButton.IsEnabled = false;
        DeleteSystemButton.IsEnabled = false;
        Closed += (_, _) => ClearSystemImagePreview();

        // Localize the emergency return button (WPF DynamicResource ReturnButton parity)
        EmergencyButton.Content = _localization.GetString("ReturnButton");
        ToolTip.SetTip(EmergencyButton,
            _localization.GetString("ClickHereIfTheLoadingScreenIsStuckToReturnToTheMainMenu"));

        // Localize the System Help panel title (WPF DeveloperSuggestion label parity)
        HelpTitleTextBlock.Text = _localization.GetString("DeveloperSuggestion");
        ToolTip.SetTip(HelpTitleTextBlock,
            _localization.GetString("TooltipDeveloperSuggestionLabel"));

        ApplyExpanderSettings();
    }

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
        try
        {
            ClearSystemHelp();

            if (SystemNameDropdown.SelectedItem == null)
            {
                await _messageBox.ShowAsync(UserDialogRequest.Warning("Pleaseselectasystemtodelete", "Warning"));
                return;
            }

            var selectedSystemName = SystemNameDropdown.SelectedItem.ToString()!;

            var result = await _messageBox.ShowDialogAsync(UserDialogRequest.Question("Areyousureyouwanttodeletethis", "Confirmation"));
            if (result != CoreMessageBoxResult.Yes) return;

            await _writer.DeleteSystemAsync(selectedSystemName);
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
            _logger.Error(ex, "Error in method DeleteSystemButton_ClickAsync");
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
            catch (InvalidOperationException ex)
            {
                await _messageBox.ShowAsync(UserDialogRequest.Error(UserDialogText.Localized("FailedToSaveSystem"), UserDialogText.Localized("Error"), additionalMessageParts: [UserDialogText.Localized("CheckFilePermissions"), UserDialogText.Concat(UserDialogText.Localized("ErrorDetails"), UserDialogText.Literal(" " + (ex.InnerException?.Message ?? "Unknown error")))]));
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