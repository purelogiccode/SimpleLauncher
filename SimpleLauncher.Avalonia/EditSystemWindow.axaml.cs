using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.Favorites;
using SimpleLauncher.Avalonia.Services.PlayHistory;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.PlaySound;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.UnifiedSettings;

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
    private readonly IUserDialogService _messageBox;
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

    /// <summary>
    ///     Gets whether a system configuration was saved or deleted in this dialog. Used by the
    ///     caller to skip an expensive reload when the user simply cancelled/closed the editor.
    /// </summary>
    public bool ConfigurationChanged { get; private set; }

    public EditSystemWindow(
        PlaySoundEffects playSoundEffects,
        IConfiguration configuration,
        IUserDialogService messageBox,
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

}
