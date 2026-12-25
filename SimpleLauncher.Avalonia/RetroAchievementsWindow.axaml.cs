using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.Extensions.DependencyInjection;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.RetroAchievements;
using SimpleLauncher.Avalonia.ViewModels;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.Lifecycle;
using SimpleLauncher.Core.Services.PlaySound;
using SimpleLauncher.Core.Services.SettingsManager;
using IResourceProvider = SimpleLauncher.Core.Interfaces.IResourceProvider;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia;

/// <summary>
///     Window for browsing RetroAchievements user profile, unlocks, and completion progress.
/// </summary>
internal partial class RetroAchievementsWindow : Window
{
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBox;
    private readonly PlaySoundEffects _playSoundEffects;
    private readonly IResourceProvider _resourceProvider;
    private readonly IServiceProvider _serviceProvider;
    private readonly RetroAchievementsViewModel _viewModel;

    // AV-21: generation counter invalidates superseded tab loads (rapid tab
    // switches overlap; only the latest load may touch the UI), and _isClosed
    // guards UI updates after the window closed mid-load.
    private readonly OperationGeneration _loadGeneration = new();
    private CancellationTokenSource? _activeLoadCts;
    private bool _isClosed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RetroAchievementsWindow" /> class.
    /// </summary>
    /// <param name="playSoundEffects">The sound effects service.</param>
    /// <param name="logger">The error logging service.</param>
    /// <param name="settings">The application settings manager.</param>
    /// <param name="raService">The RetroAchievements API service.</param>
    /// <param name="messageBox">The message box service.</param>
    /// <param name="resourceProvider">The resource provider for localized strings.</param>
    /// <param name="localization">The localization service.</param>
    /// <param name="serviceProvider">The service provider used to create child dialogs.</param>
    public RetroAchievementsWindow(PlaySoundEffects playSoundEffects, ILogger logger, SettingsManagerService settings,
        RetroAchievementsService raService, IUserDialogService messageBox,
        IResourceProvider resourceProvider, LocalizationService localization, IServiceProvider serviceProvider)
    {
        InitializeComponent();

        _playSoundEffects = playSoundEffects;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _messageBox = messageBox;
        _resourceProvider = resourceProvider;
        _serviceProvider = serviceProvider;

        // Localize the emergency return button (WPF DynamicResource ReturnButton parity)
        EmergencyReturnButton.Content = localization.GetString("ReturnButton");
        ToolTip.SetTip(EmergencyReturnButton,
            localization.GetString("ClickHereIfTheLoadingScreenIsStuckToReturnToTheMainMenu"));

        _viewModel = new RetroAchievementsViewModel(
            _messageBox,
            _resourceProvider,
            settings,
            raService,
            logger);

        DataContext = _viewModel;

        // Loaded (not Opened): IsCurrentLoad requires IsLoaded, and Avalonia raises
        // Opened before the window reaches the Loaded state. The no-credentials path
        // completes synchronously, which would otherwise leave the loading overlay stuck.
        Loaded += RetroAchievementsWindow_Loaded;
        Closed += (_, _) =>
        {
            _isClosed = true;
            _loadGeneration.Invalidate(); // Invalidate any load still in flight.
            CancelActiveLoad();
        };
    }

    /// <summary>
    ///     Whether the given load is still the latest one and the window is alive.
    /// </summary>
    private bool IsCurrentLoad(long generation)
    {
        return !_isClosed && IsLoaded && _loadGeneration.IsCurrent(generation);
    }

    private (long Generation, CancellationToken CancellationToken) BeginLoad()
    {
        var generation = _loadGeneration.Next();
        // Cancel the previous load, but do not dispose its CTS while the superseded
        // HttpClient request may still be using its token (disposing concurrently can
        // surface ObjectDisposedException instead of a quiet cancellation). The CTS
        // becomes collectable once that load finishes.
        var previous = _activeLoadCts;
        var current = new CancellationTokenSource();
        _activeLoadCts = current;
        previous?.Cancel();
        return (generation, current.Token);
    }

    private void CancelActiveLoad()
    {
        var active = _activeLoadCts;
        _activeLoadCts = null;
        active?.Cancel();
    }

    private void TabControl_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.Source is not TabControl { SelectedItem: TabItem selectedTab })
                return;

            if (!selectedTab.IsSelected) return;

            switch (selectedTab.Tag?.ToString())
            {
                case "MyProfile":
                    _playSoundEffects.PlayNotificationSound();
                    _ = LoadUserProfileAsync();
                    break;
                case "Unlocks":
                    _playSoundEffects.PlayNotificationSound();
                    _ = LoadUnlocksByDateAsync();
                    break;
                case "UserProgress":
                    _playSoundEffects.PlayNotificationSound();
                    _ = LoadUserProgressAsync();
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in TabControl_SelectionChanged of RetroAchievementsWindow");
        }
    }

    private void RetroAchievementsWindow_Loaded(object? sender, RoutedEventArgs e)
    {
        try
        {
            _ = LoadUserProfileAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in RetroAchievementsWindow_Loaded");
        }
    }

    private async Task LoadUserProfileAsync()
    {
        var (generation, cancellationToken) = BeginLoad();
        _logger.Debug("Fetching user profile...");
        SetLoadingState(true);

        try
        {
            await _viewModel.LoadUserProfileAsync(cancellationToken);

            // AV-21: superseded by a newer tab load, or the window closed mid-load.
            if (!IsCurrentLoad(generation)) return;

            // Toggle overlays
            UserProfilePanel.IsVisible = !_viewModel.NoProfileVisible;
            NoProfileOverlay.IsVisible = _viewModel.NoProfileVisible;

            if (_viewModel.NoProfileVisible)
            {
                NoProfileMainMessage.Text = _viewModel.NoProfileMainMessage;
                NoProfileSubMessage.Text = _viewModel.NoProfileSubMessage;
                return;
            }

            // Update profile header
            UserProfileUser.Text = _viewModel.ProfileUser;
            UserProfileMotto.Text = _viewModel.ProfileMotto;
            UserProfileRichPresence.Text = _viewModel.ProfileRichPresence;

            // Update stats
            PointsValue.Text = _viewModel.ProfilePoints;
            TruePointsValue.Text = _viewModel.ProfileTruePoints;
            RankValue.Text = _viewModel.ProfileRank;

            // Update detailed info
            UserProfileMemberSince.Text = _viewModel.ProfileMemberSince;
            UserProfileId.Text = _viewModel.ProfileId;
            UserProfileContributions.Text = _viewModel.ProfileContributions;
            UserProfileSoftcorePoints.Text = _viewModel.ProfileSoftcorePoints;
            UserProfilePermissions.Text = _viewModel.ProfilePermissions;
            UserProfileStatus.Text = _viewModel.ProfileStatus;
            UserProfileProfileId.Text = _viewModel.ProfileProfileId;
            UserProfileWallActive.Text = _viewModel.ProfileWallActive;

            // Update profile image
            UserProfilePic.Url = _viewModel.ProfileImageUrl;

            // Bind recently played games
            UserProfileRecentlyPlayed.ItemsSource = _viewModel.RecentlyPlayedGames;
        }
        finally
        {
            // Only the latest load may hide the shared overlay; an exception must never
            // leave it stuck (it is closed here on every path).
            if (IsCurrentLoad(generation)) SetLoadingState(false);
        }
    }

    private async Task LoadUnlocksByDateAsync()
    {
        var (generation, cancellationToken) = BeginLoad();
        _logger.Debug("Fetching earned achievements by date...");
        SetLoadingState(true);

        try
        {
            // Sync DatePickers with ViewModel (Avalonia DatePicker uses DateTimeOffset)
            FromDatePicker.SelectedDate = ToDateTimeOffset(_viewModel.FromDate);
            ToDatePicker.SelectedDate = ToDateTimeOffset(_viewModel.ToDate);

            await _viewModel.LoadUnlocksByDateAsync(cancellationToken);

            // AV-21: superseded by a newer tab load, or the window closed mid-load.
            if (!IsCurrentLoad(generation)) return;

            // Bind unlocks data
            UnlocksDataGrid.ItemsSource = _viewModel.Unlocks;

            // Update totals
            TotalUnlocksInRangeText.Text = _viewModel.TotalUnlocksInRange;
            TotalPointsEarnedInRangeText.Text = _viewModel.TotalPointsEarnedInRange;

            // Toggle overlay
            NoUnlocksOverlay.IsVisible = _viewModel.NoUnlocksVisible;
            if (_viewModel.NoUnlocksVisible) NoUnlocksMessage.Text = _viewModel.NoUnlocksMessage;

            FetchUnlocksButton.IsEnabled = _viewModel.FetchUnlocksEnabled;
        }
        finally
        {
            // Only the latest load may hide the shared overlay; an exception must never
            // leave it stuck (it is closed here on every path).
            if (IsCurrentLoad(generation)) SetLoadingState(false);
        }
    }

    private async void FetchUnlocksClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            // Sync ViewModel with DatePickers before fetching
            _viewModel.FromDate = FromDatePicker.SelectedDate?.DateTime;
            _viewModel.ToDate = ToDatePicker.SelectedDate?.DateTime;

            await _viewModel.FetchUnlocksCommand.ExecuteAsync(null);
            // AV-21: the window may have closed while fetching.
            if (_isClosed || !IsLoaded) return;

            UnlocksDataGrid.ItemsSource = _viewModel.Unlocks;
            TotalUnlocksInRangeText.Text = _viewModel.TotalUnlocksInRange;
            TotalPointsEarnedInRangeText.Text = _viewModel.TotalPointsEarnedInRange;
            NoUnlocksOverlay.IsVisible = _viewModel.NoUnlocksVisible;
            if (_viewModel.NoUnlocksVisible) NoUnlocksMessage.Text = _viewModel.NoUnlocksMessage;

            FetchUnlocksButton.IsEnabled = _viewModel.FetchUnlocksEnabled;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to fetch unlocks by date");
        }
    }

    private async void ResetDatesClickAsync(object? sender, RoutedEventArgs e)
    {
        try
        {
            _logger.Debug("Resetting dates and fetching unlocks...");

            await _viewModel.ResetDatesCommand.ExecuteAsync(null);
            // AV-21: the window may have closed while fetching.
            if (_isClosed || !IsLoaded) return;

            UnlocksDataGrid.ItemsSource = _viewModel.Unlocks;
            TotalUnlocksInRangeText.Text = _viewModel.TotalUnlocksInRange;
            TotalPointsEarnedInRangeText.Text = _viewModel.TotalPointsEarnedInRange;
            NoUnlocksOverlay.IsVisible = _viewModel.NoUnlocksVisible;
            if (_viewModel.NoUnlocksVisible) NoUnlocksMessage.Text = _viewModel.NoUnlocksMessage;

            FromDatePicker.SelectedDate = ToDateTimeOffset(_viewModel.FromDate);
            ToDatePicker.SelectedDate = ToDateTimeOffset(_viewModel.ToDate);
            FetchUnlocksButton.IsEnabled = _viewModel.FetchUnlocksEnabled;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to reset date range");
        }
    }

    private async Task LoadUserProgressAsync()
    {
        var (generation, cancellationToken) = BeginLoad();
        _logger.Debug("Fetching user completion progress...");
        SetLoadingState(true);

        try
        {
            await _viewModel.LoadUserProgressAsync(cancellationToken);

            // AV-21: superseded by a newer tab load, or the window closed mid-load.
            if (!IsCurrentLoad(generation)) return;

            // Bind user progress data
            UserProgressDataGrid.ItemsSource = _viewModel.UserProgress;

            // Toggle overlay
            NoUserProgressOverlay.IsVisible = _viewModel.NoUserProgressVisible;
            if (_viewModel.NoUserProgressVisible)
            {
                NoUserProgressMainMessage.Text = _viewModel.NoUserProgressMainMessage;
                NoUserProgressSubMessage.Text = _viewModel.NoUserProgressSubMessage;
            }
        }
        finally
        {
            // Only the latest load may hide the shared overlay; an exception must never
            // leave it stuck (it is closed here on every path).
            if (IsCurrentLoad(generation)) SetLoadingState(false);
        }
    }

    private async void OpenUrlInBrowserAsync(string url)
    {
        try
        {
            _playSoundEffects.PlayNotificationSound();
            // AV-15: validate the http(s) scheme and open via the cross-platform
            // launcher instead of assuming Windows shell-execute.
            if (!await ExternalLinkHelper.TryOpenUrlAsync(url, GetTopLevel(this)))
            {
                _logger.Information("Unable to open URL: invalid or unreachable URL");
                await _messageBox.ShowAsync(UserDialogRequest.Error("Unabletoopenthelink", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
            }
        }
        catch (Exception ex)
        {
            _logger.Information(ex, $"Error opening URL: {url}");
            await _messageBox.ShowAsync(UserDialogRequest.Error("Unabletoopenthelink", "Error", additionalMessageKeys: ["Theerrorwasreportedtothedeveloper"]));
        }
    }

    private void ViewProfileOnRaButton_Click(object? sender, RoutedEventArgs e)
    {
        var url = _viewModel.GetProfileUrl();
        if (!string.IsNullOrWhiteSpace(url)) OpenUrlInBrowserAsync(url);
    }

    private async void OpenRaSettings_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var settingsWindow = _serviceProvider.GetRequiredService<RetroAchievementsSettingsWindow>();
            _playSoundEffects.PlayNotificationSound();
            await settingsWindow.ShowDialog(this);

            // AV-21: the window may have closed while the settings dialog was open.
            if (_isClosed || !IsLoaded) return;

            // Reload current tab
            if (TabControl.SelectedItem is TabItem selectedTab)
            {
                switch (selectedTab.Tag?.ToString())
                {
                    case "MyProfile":
                        _playSoundEffects.PlayNotificationSound();
                        _ = LoadUserProfileAsync();
                        break;
                    case "Unlocks":
                        _playSoundEffects.PlayNotificationSound();
                        _ = LoadUnlocksByDateAsync();
                        break;
                    case "UserProgress":
                        _playSoundEffects.PlayNotificationSound();
                        _ = LoadUserProgressAsync();
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error in method OpenRaSettings_Click");
        }
    }

    /// <summary>
    ///     Toggles the loading overlay with an optional message.
    /// </summary>
    /// <param name="isLoading">Whether to show or hide the loading overlay.</param>
    /// <param name="message">Optional message to display while loading.</param>
    public void SetLoadingState(bool isLoading, string? message = null)
    {
        LoadingOverlay.IsVisible = isLoading;
        if (isLoading) LoadingOverlayMessage.Text = message ?? _resourceProvider.GetString("Loading", "Loading...");
    }

    private void EmergencyOverlayRelease_Click(object? sender, RoutedEventArgs e)
    {
        _playSoundEffects.PlayNotificationSound();
        LoadingOverlay.IsVisible = false;

        _logger.Debug("[Emergency] User forced overlay dismissal in RetroAchievements Window");
    }

    private static DateTimeOffset? ToDateTimeOffset(DateTime? date)
    {
        return date is { } d ? new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Local)) : null;
    }
}
