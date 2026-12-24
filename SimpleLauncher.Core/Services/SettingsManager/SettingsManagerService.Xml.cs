using System.Globalization;
using System.Xml.Linq;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services.SettingsManager;

public partial class SettingsManagerService
{
    private static XElement BuildXElement(SettingsManagerService s)
    {
        return new XElement("Settings",
            // Application Settings
            new XElement("Application",
                new XElement("ThumbnailSize", s.ThumbnailSize),
                new XElement("ThumbnailSizeForSystem", s.ThumbnailSizeForSystem),
                new XElement("GamesPerPage", s.GamesPerPage),
                new XElement("ShowGames", s.ShowGames),
                new XElement("ViewMode", s.ViewMode),
                new XElement("EnableGamePadNavigation", s.EnableGamePadNavigation),
                new XElement("VideoUrl", s.VideoUrl),
                new XElement("InfoUrl", s.InfoUrl),
                new XElement("BaseTheme", s.BaseTheme),
                new XElement("AccentColor", s.AccentColor),
                new XElement("StyleVariant", s.StyleVariant),
                new XElement("Language", s.Language),
                new XElement("DeadZoneX", s.DeadZoneX.ToString(CultureInfo.InvariantCulture)),
                new XElement("DeadZoneY", s.DeadZoneY.ToString(CultureInfo.InvariantCulture)),
                new XElement("ButtonAspectRatio", s.ButtonAspectRatio),
                new XElement("FilenameDisplayMode", s.FilenameDisplayMode),
                new XElement("DisplayMachineName", s.DisplayMachineName),
                new XElement("FilenameFontSize", s.FilenameFontSize),
                new XElement("MachineNameFontSize", s.MachineNameFontSize),
                new XElement("EnableFuzzyMatching", s.EnableFuzzyMatching),
                new XElement("FuzzyMatchingThreshold", s.FuzzyMatchingThreshold.ToString(CultureInfo.InvariantCulture)),
                new XElement("EnableAnnotationStripping", s.EnableAnnotationStripping),
                new XElement("EnableNotificationSound", s.EnableNotificationSound),
                new XElement("CustomNotificationSoundFile", s.CustomNotificationSoundFile),
                new XElement("RaUsername", s.RaUsername),
                new XElement("RaApiKey", s.EncryptString(s.RaApiKey)),
                new XElement("RaPassword", s.EncryptString(s.RaPassword)),
                new XElement("RaToken", s.EncryptString(s.RaToken)),
                new XElement("OverlayRetroAchievementButton", s.OverlayRetroAchievementButton),
                new XElement("OverlayOpenVideoButton", s.OverlayOpenVideoButton),
                new XElement("OverlayOpenInfoButton", s.OverlayOpenInfoButton),
                new XElement("AdditionalSystemFoldersExpanded", s.AdditionalSystemFoldersExpanded),
                new XElement("Emulator1Expanded", s.Emulator1Expanded),
                new XElement("Emulator2Expanded", s.Emulator2Expanded),
                new XElement("Emulator3Expanded", s.Emulator3Expanded),
                new XElement("Emulator4Expanded", s.Emulator4Expanded),
                new XElement("Emulator5Expanded", s.Emulator5Expanded)
            ),

            // Delegate emulator serialization to each emulator's ToXElement
            s.Ares.ToXElement(),
            s.Azahar.ToXElement(),
            s.Blastem.ToXElement(),
            s.Cemu.ToXElement(),
            s.Daphne.ToXElement(),
            s.Dolphin.ToXElement(),
            s.DuckStation.ToXElement(),
            s.Flycast.ToXElement(),
            s.Mame.ToXElement(),
            s.Mednafen.ToXElement(),
            s.Mesen.ToXElement(),
            s.Pcsx2.ToXElement(),
            s.Raine.ToXElement(),
            s.Redream.ToXElement(),
            s.RetroArch.ToXElement(),
            s.Rpcs3.ToXElement(),
            s.SegaModel2.ToXElement(),
            s.Stella.ToXElement(),
            s.Supermodel.ToXElement(),
            s.Xenia.ToXElement(),
            s.Yumir.ToXElement(),

            // SystemPlayTimes
            new XElement("SystemPlayTimes",
                s.SystemPlayTimes.Select(static pt =>
                    new XElement("SystemPlayTime",
                        new XElement("SystemName", pt.SystemName),
                        new XElement("PlayTime", pt.PlayTimeSeconds)
                    )
                )
            )
        );
    }

    private void LoadFromXml(XElement settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Application Settings Fallback Logic
        var app = settings.Element("Application");
        LoadApplicationSection(app, settings);
        LoadRemainingSections(settings);
    }

    /// <summary>
    ///     Applies the Application section. Shared by the XML loader and the unified-database
    ///     importer so both paths enforce identical validation. Missing keys keep their current
    ///     values; invalid values fall back to safe defaults.
    /// </summary>
    private void LoadApplicationSection(XElement? app, XElement settings)
    {
        ThumbnailSize =
            ValidateThumbnailSize(
                app?.Element("ThumbnailSize")?.Value ?? settings.Element("ThumbnailSize")?.Value ?? "");
        ThumbnailSizeForSystem = ValidateThumbnailSizeForSystem(app?.Element("ThumbnailSizeForSystem")?.Value ??
                                                                settings.Element("ThumbnailSizeForSystem")?.Value ??
                                                                "");
        GamesPerPage =
            ValidateGamesPerPage(app?.Element("GamesPerPage")?.Value ?? settings.Element("GamesPerPage")?.Value ?? "");
        ShowGames = ValidateShowGames(app?.Element("ShowGames")?.Value ?? settings.Element("ShowGames")?.Value ?? "");
        ViewMode = ValidateViewMode(app?.Element("ViewMode")?.Value ?? settings.Element("ViewMode")?.Value ?? "");

        if (bool.TryParse(
                app?.Element("EnableGamePadNavigation")?.Value ?? settings.Element("EnableGamePadNavigation")?.Value,
                out var gp))
        {
            EnableGamePadNavigation = gp;
        }

        VideoUrl = app?.Element("VideoUrl")?.Value ?? settings.Element("VideoUrl")?.Value ?? VideoUrl;
        InfoUrl = app?.Element("InfoUrl")?.Value ?? settings.Element("InfoUrl")?.Value ?? InfoUrl;
        BaseTheme = ValidateBaseTheme(app?.Element("BaseTheme")?.Value ??
                                      settings.Element("BaseTheme")?.Value ?? BaseTheme);
        AccentColor = ValidateAccentColor(app?.Element("AccentColor")?.Value ??
                                          settings.Element("AccentColor")?.Value ?? AccentColor);
        StyleVariant =
            ValidateStyleVariant(app?.Element("StyleVariant")?.Value ?? settings.Element("StyleVariant")?.Value ?? "");
        Language = app?.Element("Language")?.Value ?? settings.Element("Language")?.Value ?? Language;
        ButtonAspectRatio = ValidateButtonAspectRatio(app?.Element("ButtonAspectRatio")?.Value ??
                                                      settings.Element("ButtonAspectRatio")?.Value ?? "");
        FilenameDisplayMode = ValidateFilenameDisplayMode(app?.Element("FilenameDisplayMode")?.Value ??
                                                          settings.Element("FilenameDisplayMode")?.Value ?? "");
        if (bool.TryParse(app?.Element("DisplayMachineName")?.Value ?? settings.Element("DisplayMachineName")?.Value,
                out var dmn))
        {
            DisplayMachineName = dmn;
        }

        FilenameFontSize = ValidateFontSize(app?.Element("FilenameFontSize")?.Value ??
                                            settings.Element("FilenameFontSize")?.Value ?? "");
        MachineNameFontSize = ValidateFontSize(app?.Element("MachineNameFontSize")?.Value ??
                                               settings.Element("MachineNameFontSize")?.Value ?? "");

        RaUsername = app?.Element("RaUsername")?.Value ?? settings.Element("RaUsername")?.Value ??
            settings.Element("RA_Username")?.Value ?? RaUsername;
        RaApiKey = DecryptString(app?.Element("RaApiKey")?.Value ??
                                 settings.Element("RaApiKey")?.Value ??
                                 settings.Element("RA_ApiKey")?.Value ?? RaApiKey) ?? "";
        RaPassword =
            DecryptString(app?.Element("RaPassword")?.Value ?? settings.Element("RaPassword")?.Value ?? RaPassword) ??
            "";
        RaToken = DecryptString(app?.Element("RaToken")?.Value ?? settings.Element("RaToken")?.Value ?? RaToken) ?? "";

        if (float.TryParse(app?.Element("DeadZoneX")?.Value ?? settings.Element("DeadZoneX")?.Value, NumberStyles.Any,
                CultureInfo.InvariantCulture, out var dzx))
        {
            DeadZoneX = dzx;
        }

        if (float.TryParse(app?.Element("DeadZoneY")?.Value ?? settings.Element("DeadZoneY")?.Value, NumberStyles.Any,
                CultureInfo.InvariantCulture, out var dzy))
        {
            DeadZoneY = dzy;
        }

        if (bool.TryParse(app?.Element("EnableFuzzyMatching")?.Value ?? settings.Element("EnableFuzzyMatching")?.Value,
                out var fm))
        {
            EnableFuzzyMatching = fm;
        }

        if (double.TryParse(
                app?.Element("FuzzyMatchingThreshold")?.Value ?? settings.Element("FuzzyMatchingThreshold")?.Value,
                NumberStyles.Any, CultureInfo.InvariantCulture, out var fmt))
        {
            FuzzyMatchingThreshold = fmt;
        }

        if (bool.TryParse(
                app?.Element("EnableAnnotationStripping")?.Value ??
                settings.Element("EnableAnnotationStripping")?.Value, out var ans))
        {
            EnableAnnotationStripping = ans;
        }

        if (bool.TryParse(
                app?.Element("EnableNotificationSound")?.Value ?? settings.Element("EnableNotificationSound")?.Value,
                out var ens))
        {
            EnableNotificationSound = ens;
        }

        CustomNotificationSoundFile = app?.Element("CustomNotificationSoundFile")?.Value ??
                                      settings.Element("CustomNotificationSoundFile")?.Value ??
                                      CustomNotificationSoundFile;
        if (bool.TryParse(
                app?.Element("OverlayRetroAchievementButton")?.Value ??
                settings.Element("OverlayRetroAchievementButton")?.Value, out var ora))
        {
            OverlayRetroAchievementButton = ora;
        }

        if (bool.TryParse(
                app?.Element("OverlayOpenVideoButton")?.Value ?? settings.Element("OverlayOpenVideoButton")?.Value,
                out var ovb))
        {
            OverlayOpenVideoButton = ovb;
        }

        if (bool.TryParse(
                app?.Element("OverlayOpenInfoButton")?.Value ?? settings.Element("OverlayOpenInfoButton")?.Value,
                out var oib))
        {
            OverlayOpenInfoButton = oib;
        }

        if (bool.TryParse(
                app?.Element("AdditionalSystemFoldersExpanded")?.Value ??
                settings.Element("AdditionalSystemFoldersExpanded")?.Value, out var asfe))
        {
            AdditionalSystemFoldersExpanded = asfe;
        }

        if (bool.TryParse(app?.Element("Emulator1Expanded")?.Value ?? settings.Element("Emulator1Expanded")?.Value,
                out var e1E))
        {
            Emulator1Expanded = e1E;
        }

        if (bool.TryParse(app?.Element("Emulator2Expanded")?.Value ?? settings.Element("Emulator2Expanded")?.Value,
                out var e2E))
        {
            Emulator2Expanded = e2E;
        }

        if (bool.TryParse(app?.Element("Emulator3Expanded")?.Value ?? settings.Element("Emulator3Expanded")?.Value,
                out var e3E))
        {
            Emulator3Expanded = e3E;
        }

        if (bool.TryParse(app?.Element("Emulator4Expanded")?.Value ?? settings.Element("Emulator4Expanded")?.Value,
                out var e4E))
        {
            Emulator4Expanded = e4E;
        }

        if (bool.TryParse(app?.Element("Emulator5Expanded")?.Value ?? settings.Element("Emulator5Expanded")?.Value,
                out var e5E))
        {
            Emulator5Expanded = e5E;
        }
    }

    /// <summary>Loads emulator sections and per-system play times (XML loader path).</summary>
    private void LoadRemainingSections(XElement settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // Delegate emulator settings loading to each emulator's LoadFromXml
        Ares.LoadFromXml(settings);
        Azahar.LoadFromXml(settings);
        Blastem.LoadFromXml(settings);
        Cemu.LoadFromXml(settings);
        Daphne.LoadFromXml(settings);
        Dolphin.LoadFromXml(settings);
        DuckStation.LoadFromXml(settings);
        Flycast.LoadFromXml(settings);
        Mame.LoadFromXml(settings);
        Mednafen.LoadFromXml(settings);
        Mesen.LoadFromXml(settings);
        Pcsx2.LoadFromXml(settings);
        Raine.LoadFromXml(settings);
        Redream.LoadFromXml(settings);
        RetroArch.LoadFromXml(settings);
        Rpcs3.LoadFromXml(settings);
        SegaModel2.LoadFromXml(settings);
        Stella.LoadFromXml(settings);
        Supermodel.LoadFromXml(settings);
        Xenia.LoadFromXml(settings);
        Yumir.LoadFromXml(settings);

        // SystemPlayTimes
        var playTimes = settings.Element("SystemPlayTimes");
        if (playTimes != null)
        {
            SystemPlayTimes.Clear();
            foreach (var pt in playTimes.Elements("SystemPlayTime"))
            {
                var playTimeValue = pt.Element("PlayTime")?.Value ?? "0";
                if (long.TryParse(playTimeValue, CultureInfo.InvariantCulture, out var seconds))
                {
                    // New format: stored as total seconds
                }
                else if (TimeSpan.TryParse(playTimeValue, CultureInfo.InvariantCulture, out var ts))
                {
                    seconds = (long)ts.TotalSeconds;
                }
                else
                {
                    seconds = 0;
                }

                SystemPlayTimes.Add(new SystemPlayTime
                {
                    SystemName = pt.Element("SystemName")?.Value ?? "",
                    PlayTimeSeconds = seconds
                });
            }
        }
    }
}
