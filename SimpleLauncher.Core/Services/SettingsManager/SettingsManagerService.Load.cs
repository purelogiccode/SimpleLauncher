using System.Xml;
using System.Xml.Linq;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Core.Services.SettingsManager;

/// <summary>
///     Settings loading, legacy XML fallback, and credential translation concerns split from
///     <see cref="SettingsManagerService" />.
/// </summary>
public partial class SettingsManagerService
{
    /// <summary>
    ///     Loads settings from an explicit legacy XML file path without side effects.
    ///     Used by the one-time legacy migration (test seam: arbitrary folders).
    ///     When the file is missing or corrupt the current values are kept and no
    ///     file is created (unlike <see cref="Load" />).
    /// </summary>
    /// <returns>
    ///     True when the file existed and was parsed; false when it is missing or unreadable
    ///     (callers must not treat the untouched defaults as user data in that case).
    /// </returns>
    internal bool LoadFromLegacyFile(string path)
    {
        XElement? settings = null;

        if (File.Exists(path))
        {
            try
            {
                var readerSettings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null
                };
                using var reader = XmlReader.Create(path, readerSettings);
                settings = XElement.Load(reader);
            }
            catch (Exception ex)
            {
                // Expected user-data condition (a corrupt legacy file simply imports as
                // empty): Information level so it is never reported as a bug.
                _logger.Information(ex, "Error loading legacy settings file '{Path}'", path);
            }
        }

        if (settings is null)
            return false;

        _settingsLock.EnterWriteLock();
        try
        {
            LoadFromXml(settings);
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }

        return true;
    }

    private string EncryptString(string plainText)
    {
        if (string.IsNullOrEmpty(plainText)) return plainText;

        try
        {
            return _credentialProtector.Protect(plainText);
        }
        catch (Exception ex)
        {
            // Security-relevant: the credential would previously be persisted in plain text
            // without any indication. Log at Warning (a genuine DPAPI/environment failure, not
            // an expected user condition) and abort the save instead of writing an empty value
            // that would overwrite the previously stored credential.
            _logger.Warning(ex,
                "Credential protection failed; the credential will not be persisted in plain text");
            throw new CredentialProtectionException(
                "Credential protection failed; the credential cannot be persisted safely.", ex);
        }
    }

    private string DecryptString(string storedValue)
    {
        if (string.IsNullOrEmpty(storedValue)) return storedValue;

        if (storedValue.StartsWith(EncryptedPrefix, StringComparison.Ordinal))
        {
            var legacyValue = storedValue[EncryptedPrefix.Length..];
            try
            {
                // Unprotect returns null when the blob cannot be decrypted (different
                // user/machine, corruption). Fall back to the raw value instead of
                // returning null: callers would otherwise load "" and the next save would
                // permanently erase a credential that was merely unreadable here.
                return _credentialProtector.Unprotect(legacyValue) ?? legacyValue;
            }
            catch
            {
                return legacyValue;
            }
        }

        try
        {
            return _credentialProtector.Unprotect(storedValue) ?? storedValue;
        }
        catch
        {
            return storedValue;
        }
    }

    /// <summary>
    ///     Loads settings, applying defaults if no persisted state exists.
    ///     In unified-database mode this reads <c>settings.dat</c> (falling back to the legacy
    ///     <c>settings.xml</c> when the database does not exist yet so the migrator can import it);
    ///     otherwise it reads the legacy <c>settings.xml</c> exactly as before.
    /// </summary>
    public void Load()
    {
        // A blocked/missing native SQLite library disables the unified database for this
        // session (bugs 71022-71040): read the legacy settings.xml / defaults instead of
        // failing every read and save, and never report an expected environment condition.
        if (UseUnifiedDatabase && _appDataStore.IsNativeLibraryAvailable(_logger))
        {
            var dbPath = _appDataStore.GetDatabasePath();
            var state = _appDataStore.GetFileState(dbPath, out _, out var readError, _logger);

            if (state == DatabaseFileState.Valid)
            {
                try
                {
                    LoadFromDatabase();
                    _databaseUnavailable = false;
                    return;
                }
                catch (NewerSchemaVersionException ex)
                {
                    // Another process upgraded the schema between the probe and the load:
                    // keep the newer file untouched and fall through to the legacy/default
                    // path (all saves will be refused by EnsureCreated).
                    _logger.Information(ex,
                        "The unified settings database now uses a newer schema; leaving it untouched");
                }
                catch (Exception ex) when (_appDataStore.IsExpectedEnvironmentFailure(ex))
                {
                    // A database that validated but failed to load due to an environment
                    // condition (or a race with another process). Preserve a copy and keep
                    // the file untouched for this session instead of resetting defaults over it.
                    TryPreserveUnreadableSettingsFile(dbPath);
                    _databaseUnavailable = true;
                    _logger.Information(ex,
                        "Error loading settings from the unified database; keeping the database untouched");
                    return;
                }
                catch (Exception ex)
                {
                    // A valid database failed for an unexpected reason (programming defect):
                    // surface it as an error while still protecting the user's file.
                    TryPreserveUnreadableSettingsFile(dbPath);
                    _databaseUnavailable = true;
                    _logger.Error(ex,
                        "Unexpected error loading settings from the unified database; keeping the database untouched");
                    return;
                }
            }
            else if (state == DatabaseFileState.Unreadable)
            {
                // Never call SetDefaultsAndSave here: the defaults save would DELETE the
                // user's AppSettings/EmulatorSettings/SystemPlayTimes rows. Run with the
                // in-memory defaults, suppress persistence and leave the file intact.
                TryPreserveUnreadableSettingsFile(dbPath);
                _databaseUnavailable = true;
                _logger.Information(readError,
                    "The unified settings database is currently unreadable; using in-memory defaults for this session and leaving the database untouched");
                return;
            }

            // A missing, corrupt or newer-schema database falls through to the legacy
            // file / defaults path. EnsureCreated quarantines a genuinely corrupt file or
            // refuses a newer schema when saving, so valid data is never overwritten.
        }

        XElement? settings = null;

        // Read from disk without holding any lock — disk I/O is slow and
        // does not mutate shared state, so concurrent readers are unaffected.
        if (File.Exists(_fileLocation.FilePath))
        {
            try
            {
                // Harden against XXE: prohibit DTDs and external resolution, matching
                // SystemConfigurationWriterService and EasyModeManager (CORE-27).
                var readerSettings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null
                };
                using var reader = XmlReader.Create(_fileLocation.FilePath, readerSettings);
                settings = XElement.Load(reader);
            }
            catch (Exception ex)
            {
                // Corrupt/unsupported settings.xml is user data failing, not app code:
                // Information level (never a bug report), and keep a recoverable copy before
                // SetDefaultsAndSave below replaces the file.
                TryPreserveUnreadableSettingsFile(_fileLocation.FilePath);
                _logger.Information(ex, "Error loading settings.xml");
            }
        }

        // Take a write lock only for the in-memory property updates.
        _settingsLock.EnterWriteLock();
        try
        {
            if (settings != null)
                LoadFromXml(settings);
            else
                SetDefaultsAndSave();
        }
        finally
        {
            _settingsLock.ExitWriteLock();
        }
    }

    /// <summary>
    ///     Copies an unreadable settings file aside before a defaults save can overwrite it.
    ///     Best effort: failing to preserve the copy must never block startup.
    /// </summary>
    private void TryPreserveUnreadableSettingsFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return;

            var backupPath = $"{path}.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}";
            File.Copy(path, backupPath, false);
            _logger.Information("Preserved the unreadable settings file as {BackupPath}", backupPath);
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Could not preserve the unreadable settings file {Path}", path);
        }
    }
}