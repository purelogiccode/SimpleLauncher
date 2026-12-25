using System.Globalization;
using System.Xml.Linq;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SettingsManager.EmulatorSettings;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Core.Services.SettingsManager;

/// <summary>
///     Settings persistence exchange for the legacy XML loader/saver and the unified SQLite backend.
///     Split from <see cref="SettingsManagerService" /> by persistence concern.
/// </summary>
public partial class SettingsManagerService
{
    // ── Unified-database backend (WPF/Avalonia opt in via useUnifiedDatabase) ──

    /// <summary>
    ///     Exports the Application section as a key/value dictionary (values use invariant
    ///     formatting; secrets stay encrypted exactly as they are written to XML).
    /// </summary>
    public Dictionary<string, string> ExportAppSettings()
    {
        _settingsLock.EnterReadLock();
        try
        {
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["ThumbnailSize"] = ThumbnailSize.ToString(CultureInfo.InvariantCulture),
                ["ThumbnailSizeForSystem"] = ThumbnailSizeForSystem.ToString(CultureInfo.InvariantCulture),
                ["GamesPerPage"] = GamesPerPage.ToString(CultureInfo.InvariantCulture),
                ["ShowGames"] = ShowGames,
                ["ViewMode"] = ViewMode,
                ["EnableGamePadNavigation"] = EnableGamePadNavigation.ToString(CultureInfo.InvariantCulture),
                ["VideoUrl"] = VideoUrl,
                ["InfoUrl"] = InfoUrl,
                ["BaseTheme"] = BaseTheme,
                ["AccentColor"] = AccentColor,
                ["StyleVariant"] = StyleVariant,
                ["Language"] = Language,
                ["DeadZoneX"] = DeadZoneX.ToString(CultureInfo.InvariantCulture),
                ["DeadZoneY"] = DeadZoneY.ToString(CultureInfo.InvariantCulture),
                ["ButtonAspectRatio"] = ButtonAspectRatio,
                ["FilenameDisplayMode"] = FilenameDisplayMode,
                ["DisplayMachineName"] = DisplayMachineName.ToString(CultureInfo.InvariantCulture),
                ["FilenameFontSize"] = FilenameFontSize,
                ["MachineNameFontSize"] = MachineNameFontSize,
                ["EnableFuzzyMatching"] = EnableFuzzyMatching.ToString(CultureInfo.InvariantCulture),
                ["FuzzyMatchingThreshold"] = FuzzyMatchingThreshold.ToString(CultureInfo.InvariantCulture),
                ["EnableAnnotationStripping"] = EnableAnnotationStripping.ToString(CultureInfo.InvariantCulture),
                ["EnableNotificationSound"] = EnableNotificationSound.ToString(CultureInfo.InvariantCulture),
                ["CustomNotificationSoundFile"] = CustomNotificationSoundFile,
                ["RaUsername"] = RaUsername,
                ["RaApiKey"] = EncryptString(RaApiKey),
                ["RaPassword"] = EncryptString(RaPassword),
                ["RaToken"] = EncryptString(RaToken),
                ["OverlayRetroAchievementButton"] =
                    OverlayRetroAchievementButton.ToString(CultureInfo.InvariantCulture),
                ["OverlayOpenVideoButton"] = OverlayOpenVideoButton.ToString(CultureInfo.InvariantCulture),
                ["OverlayOpenInfoButton"] = OverlayOpenInfoButton.ToString(CultureInfo.InvariantCulture),
                ["AdditionalSystemFoldersExpanded"] =
                    AdditionalSystemFoldersExpanded.ToString(CultureInfo.InvariantCulture),
                ["Emulator1Expanded"] = Emulator1Expanded.ToString(CultureInfo.InvariantCulture),
                ["Emulator2Expanded"] = Emulator2Expanded.ToString(CultureInfo.InvariantCulture),
                ["Emulator3Expanded"] = Emulator3Expanded.ToString(CultureInfo.InvariantCulture),
                ["Emulator4Expanded"] = Emulator4Expanded.ToString(CultureInfo.InvariantCulture),
                ["Emulator5Expanded"] = Emulator5Expanded.ToString(CultureInfo.InvariantCulture)
            };
        }
        finally
        {
            _settingsLock.ExitReadLock();
        }
    }

    /// <summary>
    ///     Imports Application-section values (same validation as the XML loader).
    ///     Missing keys keep their current values.
    /// </summary>
    public void ImportAppSettings(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        // Merge over the current exported application values so absent keys keep their current
        // settings instead of falling back to defaults through LoadApplicationSection.
        var merged = ExportAppSettings();
        foreach (var (key, value) in values) merged[key] = value;

        var app = new XElement("Application",
            merged.Select(static kvp => new XElement(kvp.Key, kvp.Value)));
        var root = new XElement("Settings", app);

        _settingsLock.EnterWriteLock();
        try
        {
            LoadApplicationSection(app, root);
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }
    }

    /// <summary>Exports every emulator settings object as a name → JSON dictionary.</summary>
    public Dictionary<string, string> ExportEmulatorSettings()
    {
        _settingsLock.EnterReadLock();
        try
        {
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Ares"] = EmulatorSettingsJson.Serialize(Ares),
                ["Azahar"] = EmulatorSettingsJson.Serialize(Azahar),
                ["Blastem"] = EmulatorSettingsJson.Serialize(Blastem),
                ["Cemu"] = EmulatorSettingsJson.Serialize(Cemu),
                ["Daphne"] = EmulatorSettingsJson.Serialize(Daphne),
                ["Dolphin"] = EmulatorSettingsJson.Serialize(Dolphin),
                ["DuckStation"] = EmulatorSettingsJson.Serialize(DuckStation),
                ["Flycast"] = EmulatorSettingsJson.Serialize(Flycast),
                ["Mame"] = EmulatorSettingsJson.Serialize(Mame),
                ["Mednafen"] = EmulatorSettingsJson.Serialize(Mednafen),
                ["Mesen"] = EmulatorSettingsJson.Serialize(Mesen),
                ["Pcsx2"] = EmulatorSettingsJson.Serialize(Pcsx2),
                ["Raine"] = EmulatorSettingsJson.Serialize(Raine),
                ["Redream"] = EmulatorSettingsJson.Serialize(Redream),
                ["RetroArch"] = EmulatorSettingsJson.Serialize(RetroArch),
                ["Rpcs3"] = EmulatorSettingsJson.Serialize(Rpcs3),
                ["SegaModel2"] = EmulatorSettingsJson.Serialize(SegaModel2),
                ["Stella"] = EmulatorSettingsJson.Serialize(Stella),
                ["Supermodel"] = EmulatorSettingsJson.Serialize(Supermodel),
                ["Xenia"] = EmulatorSettingsJson.Serialize(Xenia),
                ["Yumir"] = EmulatorSettingsJson.Serialize(Yumir)
            };
        }
        finally
        {
            _settingsLock.ExitReadLock();
        }
    }

    /// <summary>
    ///     Imports emulator settings from a name → JSON dictionary.
    ///     Corrupt or absent entries keep their current values.
    /// </summary>
    public void ImportEmulatorSettings(IReadOnlyDictionary<string, string> configs)
    {
        ArgumentNullException.ThrowIfNull(configs);

        _settingsLock.EnterWriteLock();
        try
        {
            if (configs.TryGetValue("Ares", out var ares) &&
                EmulatorSettingsJson.Deserialize<AresSettings>(ares, _logger) is { } aresV)
            {
                Ares.CopyFrom(aresV);
            }

            if (configs.TryGetValue("Azahar", out var azahar) &&
                EmulatorSettingsJson.Deserialize<AzaharSettings>(azahar, _logger) is { } azaharV)
            {
                Azahar.CopyFrom(azaharV);
            }

            if (configs.TryGetValue("Blastem", out var blastem) &&
                EmulatorSettingsJson.Deserialize<BlastemSettings>(blastem, _logger) is { } blastemV)
            {
                Blastem.CopyFrom(blastemV);
            }

            if (configs.TryGetValue("Cemu", out var cemu) &&
                EmulatorSettingsJson.Deserialize<CemuSettings>(cemu, _logger) is { } cemuV)
            {
                Cemu.CopyFrom(cemuV);
            }

            if (configs.TryGetValue("Daphne", out var daphne) &&
                EmulatorSettingsJson.Deserialize<DaphneSettings>(daphne, _logger) is { } daphneV)
            {
                Daphne.CopyFrom(daphneV);
            }

            if (configs.TryGetValue("Dolphin", out var dolphin) &&
                EmulatorSettingsJson.Deserialize<DolphinSettings>(dolphin, _logger) is { } dolphinV)
            {
                Dolphin.CopyFrom(dolphinV);
            }

            if (configs.TryGetValue("DuckStation", out var duckStation) &&
                EmulatorSettingsJson.Deserialize<DuckStationSettings>(duckStation, _logger) is { } duckStationV)
            {
                DuckStation.CopyFrom(duckStationV);
            }

            if (configs.TryGetValue("Flycast", out var flycast) &&
                EmulatorSettingsJson.Deserialize<FlycastSettings>(flycast, _logger) is { } flycastV)
            {
                Flycast.CopyFrom(flycastV);
            }

            if (configs.TryGetValue("Mame", out var mame) &&
                EmulatorSettingsJson.Deserialize<MameSettings>(mame, _logger) is { } mameV)
            {
                Mame.CopyFrom(mameV);
            }

            if (configs.TryGetValue("Mednafen", out var mednafen) &&
                EmulatorSettingsJson.Deserialize<MednafenSettings>(mednafen, _logger) is { } mednafenV)
            {
                Mednafen.CopyFrom(mednafenV);
            }

            if (configs.TryGetValue("Mesen", out var mesen) &&
                EmulatorSettingsJson.Deserialize<MesenSettings>(mesen, _logger) is { } mesenV)
            {
                Mesen.CopyFrom(mesenV);
            }

            if (configs.TryGetValue("Pcsx2", out var pcsx2) &&
                EmulatorSettingsJson.Deserialize<Pcsx2Settings>(pcsx2, _logger) is { } pcsx2V)
            {
                Pcsx2.CopyFrom(pcsx2V);
            }

            if (configs.TryGetValue("Raine", out var raine) &&
                EmulatorSettingsJson.Deserialize<RaineSettings>(raine, _logger) is { } raineV)
            {
                Raine.CopyFrom(raineV);
            }

            if (configs.TryGetValue("Redream", out var redream) &&
                EmulatorSettingsJson.Deserialize<RedreamSettings>(redream, _logger) is { } redreamV)
            {
                Redream.CopyFrom(redreamV);
            }

            if (configs.TryGetValue("RetroArch", out var retroArch) &&
                EmulatorSettingsJson.Deserialize<RetroArchSettings>(retroArch, _logger) is { } retroArchV)
            {
                RetroArch.CopyFrom(retroArchV);
            }

            if (configs.TryGetValue("Rpcs3", out var rpcs3) &&
                EmulatorSettingsJson.Deserialize<Rpcs3Settings>(rpcs3, _logger) is { } rpcs3V)
            {
                Rpcs3.CopyFrom(rpcs3V);
            }

            if (configs.TryGetValue("SegaModel2", out var segaModel2) &&
                EmulatorSettingsJson.Deserialize<SegaModel2Settings>(segaModel2, _logger) is { } segaModel2V)
            {
                SegaModel2.CopyFrom(segaModel2V);
            }

            if (configs.TryGetValue("Stella", out var stella) &&
                EmulatorSettingsJson.Deserialize<StellaSettings>(stella, _logger) is { } stellaV)
            {
                Stella.CopyFrom(stellaV);
            }

            if (configs.TryGetValue("Supermodel", out var supermodel) &&
                EmulatorSettingsJson.Deserialize<SupermodelSettings>(supermodel, _logger) is { } supermodelV)
            {
                Supermodel.CopyFrom(supermodelV);
            }

            if (configs.TryGetValue("Xenia", out var xenia) &&
                EmulatorSettingsJson.Deserialize<XeniaSettings>(xenia, _logger) is { } xeniaV)
            {
                Xenia.CopyFrom(xeniaV);
            }

            if (configs.TryGetValue("Yumir", out var yumir) &&
                EmulatorSettingsJson.Deserialize<YumirSettings>(yumir, _logger) is { } yumirV)
            {
                Yumir.CopyFrom(yumirV);
            }
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }
    }

    /// <summary>Exports per-system play times for the SystemPlayTimes table.</summary>
    public List<SystemPlayTimeRecord> ExportSystemPlayTimes()
    {
        _settingsLock.EnterReadLock();
        try
        {
            return SystemPlayTimes
                .Select(static pt => new SystemPlayTimeRecord(pt.SystemName, pt.PlayTimeSeconds))
                .ToList();
        }
        finally
        {
            _settingsLock.ExitReadLock();
        }
    }

    /// <summary>Replaces per-system play times (e.g. after loading from the database).</summary>
    public void ImportSystemPlayTimes(IReadOnlyList<SystemPlayTimeRecord> playTimes)
    {
        ArgumentNullException.ThrowIfNull(playTimes);

        _settingsLock.EnterWriteLock();
        try
        {
            SystemPlayTimes.Clear();
            foreach (var pt in playTimes)
            {
                if (string.IsNullOrWhiteSpace(pt.SystemName))
                    continue;
                SystemPlayTimes.Add(new SystemPlayTime
                {
                    SystemName = pt.SystemName,
                    PlayTimeSeconds = pt.PlayTimeSeconds
                });
            }
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }
    }

    /// <summary>Loads all settings from the unified database (creates it when missing).</summary>
    public void LoadFromDatabase(string? dbPath = null)
    {
        _appDataStore.EnsureCreated(dbPath, _logger);
        var app = _appDataStore.LoadAppSettings(dbPath);
        var emulators = _appDataStore.LoadEmulatorConfigs(dbPath);
        var playTimes = _appDataStore.LoadSystemPlayTimes(dbPath);

        if (app.Count == 0 && emulators.Count == 0 && playTimes.Count == 0)
        {
            // Fresh database with no migrated content — persist the defaults so the
            // file is complete (mirrors SetDefaultsAndSave for the XML path).
            _settingsLock.EnterWriteLock();
            try
            {
                ResetToDefaultsLocked();
            }
            finally
            {
                _settingsLock.ExitWriteLock();
            }

            SaveToDatabase(dbPath);
            return;
        }

        if (app.Count > 0)
            ImportAppSettings(app);
        if (emulators.Count > 0)
            ImportEmulatorSettings(emulators);
        ImportSystemPlayTimes(playTimes);
    }

    /// <summary>Saves all settings to the unified database.</summary>
    public void SaveToDatabase(string? dbPath = null)
    {
        var app = ExportAppSettings();
        var emulators = ExportEmulatorSettings();
        var playTimes = ExportSystemPlayTimes();

        _appDataStore.EnsureCreated(dbPath, _logger);
        _appDataStore.SaveAppSettings(app, dbPath);
        _appDataStore.SaveAllEmulatorConfigs(emulators, dbPath);
        _appDataStore.SaveSystemPlayTimes(playTimes, dbPath);
    }

    /// <summary>Resets to defaults without taking the lock (callers must hold the write lock).</summary>
    private void ResetToDefaultsLocked()
    {
        CopyFrom(new SettingsManagerService(_configuration, _logger, _credentialProtector, _messageBox,
            UseUnifiedDatabase, _appDataStore));
    }

    private void SetDefaultsAndSave()
    {
        ResetToDefaults();
        _ = SaveAsync();
    }

    /// <summary>
    ///     Updates the cumulative play time for the specified system.
    /// </summary>
    public void UpdateSystemPlayTime(string systemName, TimeSpan playTime)
    {
        if (string.IsNullOrWhiteSpace(systemName) || playTime == TimeSpan.Zero) return;

        _settingsLock.EnterWriteLock();
        try
        {
            var item = SystemPlayTimes.FirstOrDefault(s =>
                s.SystemName.Equals(systemName, StringComparison.OrdinalIgnoreCase));
            if (item == null)
            {
                item = new SystemPlayTime { SystemName = systemName, PlayTimeSeconds = 0 };
                SystemPlayTimes.Add(item);
            }

            item.PlayTimeSeconds += (long)playTime.TotalSeconds;
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }
    }
}
