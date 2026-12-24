using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services.SettingsManager;

/// <summary>
///     In-memory settings snapshot copying and default reset concerns split from
///     <see cref="SettingsManagerService" />.
/// </summary>
public partial class SettingsManagerService
{
    private void CopyFrom(SettingsManagerService other)
    {
        ArgumentNullException.ThrowIfNull(other);

        // Application Settings
        ThumbnailSize = other.ThumbnailSize;
        ThumbnailSizeForSystem = other.ThumbnailSizeForSystem;
        GamesPerPage = other.GamesPerPage;
        ShowGames = other.ShowGames;
        ViewMode = other.ViewMode;
        EnableGamePadNavigation = other.EnableGamePadNavigation;
        VideoUrl = other.VideoUrl;
        InfoUrl = other.InfoUrl;
        BaseTheme = other.BaseTheme;
        AccentColor = other.AccentColor;
        StyleVariant = other.StyleVariant;
        Language = other.Language;
        DeadZoneX = other.DeadZoneX;
        DeadZoneY = other.DeadZoneY;
        ButtonAspectRatio = other.ButtonAspectRatio;
        FilenameDisplayMode = other.FilenameDisplayMode;
        DisplayMachineName = other.DisplayMachineName;
        FilenameFontSize = other.FilenameFontSize;
        MachineNameFontSize = other.MachineNameFontSize;
        EnableFuzzyMatching = other.EnableFuzzyMatching;
        FuzzyMatchingThreshold = other.FuzzyMatchingThreshold;
        EnableAnnotationStripping = other.EnableAnnotationStripping;
        EnableNotificationSound = other.EnableNotificationSound;
        CustomNotificationSoundFile = other.CustomNotificationSoundFile;
        RaUsername = other.RaUsername;
        RaApiKey = other.RaApiKey;
        RaPassword = other.RaPassword;
        RaToken = other.RaToken;
        OverlayRetroAchievementButton = other.OverlayRetroAchievementButton;
        OverlayOpenVideoButton = other.OverlayOpenVideoButton;
        OverlayOpenInfoButton = other.OverlayOpenInfoButton;
        AdditionalSystemFoldersExpanded = other.AdditionalSystemFoldersExpanded;
        Emulator1Expanded = other.Emulator1Expanded;
        Emulator2Expanded = other.Emulator2Expanded;
        Emulator3Expanded = other.Emulator3Expanded;
        Emulator4Expanded = other.Emulator4Expanded;
        Emulator5Expanded = other.Emulator5Expanded;

        SystemPlayTimes = other.SystemPlayTimes?
            .Select(static pt => new SystemPlayTime
                { SystemName = pt.SystemName, PlayTimeSeconds = pt.PlayTimeSeconds })
            .ToList() ?? [];

        // Emulator Settings (delegate to each emulator's CopyFrom)
        Ares.CopyFrom(other.Ares);
        Azahar.CopyFrom(other.Azahar);
        Blastem.CopyFrom(other.Blastem);
        Cemu.CopyFrom(other.Cemu);
        Daphne.CopyFrom(other.Daphne);
        Dolphin.CopyFrom(other.Dolphin);
        DuckStation.CopyFrom(other.DuckStation);
        Flycast.CopyFrom(other.Flycast);
        Mame.CopyFrom(other.Mame);
        Mednafen.CopyFrom(other.Mednafen);
        Mesen.CopyFrom(other.Mesen);
        Pcsx2.CopyFrom(other.Pcsx2);
        Raine.CopyFrom(other.Raine);
        Redream.CopyFrom(other.Redream);
        RetroArch.CopyFrom(other.RetroArch);
        Rpcs3.CopyFrom(other.Rpcs3);
        SegaModel2.CopyFrom(other.SegaModel2);
        Stella.CopyFrom(other.Stella);
        Supermodel.CopyFrom(other.Supermodel);
        Xenia.CopyFrom(other.Xenia);
        Yumir.CopyFrom(other.Yumir);
    }

    /// <summary>
    ///     Resets all settings to their default values.
    /// </summary>
    public void ResetToDefaults()
    {
        _settingsLock.EnterWriteLock();
        try
        {
            ResetToDefaultsLocked();
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }
    }
}