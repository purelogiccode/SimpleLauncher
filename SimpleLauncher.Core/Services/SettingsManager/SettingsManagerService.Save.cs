using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.FileSystem;

namespace SimpleLauncher.Core.Services.SettingsManager;

/// <summary>
///     Asynchronous settings save orchestration and XML snapshot writing split from
///     <see cref="SettingsManagerService" />.
/// </summary>
public partial class SettingsManagerService
{
    /// <summary>
    ///     Asynchronously saves the current settings to the XML configuration file with retry logic.
    ///     Concurrent calls are serialized (AV-24) so overlapping saves can neither
    ///     interleave on the shared temp path nor overwrite a newer snapshot.
    /// </summary>
    public Task SaveAsync()
    {
        return Task.Run(async () =>
        {
            SettingsManagerService? snapshot = null;
            try
            {
                try
                {
                    await _saveSemaphore.WaitAsync();
                }
                catch (ObjectDisposedException)
                {
                    return; // Service is shutting down; the save cannot proceed.
                }

                try
                {
                    // Capture the snapshot AFTER acquiring the save gate. Capturing it in
                    // the caller let two overlapping saves reach the gate out of order and
                    // persist the older snapshot last; capturing here always writes the
                    // state as it is once the previous save has finished.
                    try
                    {
                        _settingsLock.EnterReadLock();
                        try
                        {
                            snapshot = new SettingsManagerService(_configuration, _logger, _credentialProtector,
                                _messageBox, UseUnifiedDatabase, _appDataStore);
                            snapshot.CopyFrom(this);
                        }
                        finally
                        {
                            _settingsLock.ExitReadLock();
                        }
                    }
                    catch (Exception ex) when (ex is ObjectDisposedException or SynchronizationLockException)
                    {
                        return; // Service disposed while the save was waiting for the gate.
                    }

                    await WriteSnapshotAsync(snapshot);
                }
                catch (CredentialProtectionException)
                {
                    // Already logged at Warning by EncryptString; the save was aborted before
                    // touching the existing stored credential. Surface the failure like the
                    // XML path does instead of silently dropping the user's changes.
                    if (_messageBox != null)
                        await _messageBox.ShowAsync(UserDialogRequest.Error("FailedToSaveSettings", "Error"));
                }
                catch (Exception ex) when (_appDataStore.IsExpectedEnvironmentFailure(ex))
                {
                    // Settings persistence is best-effort and usually fire-and-forget:
                    // never let a failed background save fault the returned task (it would
                    // surface later as an unobserved task exception / bug report). A
                    // read-only, locked, or newer-schema settings.dat is an environment
                    // issue, not a bug — and so is a blocked/missing native SQLite library
                    // (bugs 71022-71040).
                    _logger.Information(ex, "Failed to save settings");
                }
                catch (Exception ex)
                {
                    // Unexpected errors (serialization, programming bugs) stay visible.
                    _logger.Error(ex, "Failed to save settings");
                }
                finally
                {
                    try
                    {
                        _saveSemaphore.Release();
                    }
                    catch (ObjectDisposedException)
                    {
                        // Disposed mid-save during shutdown — nothing left to release to.
                    }
                }
            }
            finally
            {
                // The snapshot owns its own ReaderWriterLockSlim/SemaphoreSlim instances;
                // disposing it here (on every path, including the shutdown early-return)
                // avoids leaking a disposable service per save.
                snapshot?.Dispose();
            }
        });
    }

    private async Task WriteSnapshotAsync(SettingsManagerService snapshot)
    {
        // The unified database is skipped when the native SQLite library cannot be loaded
        // (bugs 71022-71040): fall through to the legacy settings.xml path so this session's
        // settings still persist instead of being lost on every save.
        if (snapshot.UseUnifiedDatabase && _appDataStore.IsNativeLibraryAvailable(_logger))
        {
            if (_databaseUnavailable)
            {
                // The database existed but could not be read at startup. Writing this
                // session's defaults snapshot would replace the user's real settings, so
                // leave the file untouched until the next launch can read it again.
                _logger.Information(
                    "Skipping settings save: the unified settings database was unreadable at startup and is left untouched");
                return;
            }

            try
            {
                await Task.Run(() => snapshot.SaveToDatabase());
                return;
            }
            catch (Exception ex) when (_appDataStore.IsNativeLibraryUnavailable(ex))
            {
                // The native provider failed after the probe: log once at Information and
                // fall through to settings.xml so the settings are not lost.
                _logger.Information(ex,
                    "The native SQLite library is unavailable; saving the settings to settings.xml instead");
            }
        }

        byte[] xmlBytes;
        try
        {
            var root = BuildXElement(snapshot);
            using var ms = new MemoryStream();
            root.Save(ms);
            xmlBytes = ms.ToArray();
            if (xmlBytes.Length == 0) throw new InvalidOperationException("Generated settings XML is empty.");
        }
        catch (CredentialProtectionException)
        {
            // Already logged at Warning by EncryptString; never overwrite the stored secret.
            if (_messageBox != null)
                await _messageBox.ShowAsync(UserDialogRequest.Error("FailedToSaveSettings", "Error"));
            return;
        }
        catch (Exception ex)
        {
            // Serialization failures must surface to the user like write failures did
            // before the save orchestration was split into partials.
            _logger.Error(ex, "Error saving settings.xml");
            if (_messageBox != null)
                await _messageBox.ShowAsync(UserDialogRequest.Error("FailedToSaveSettings", "Error"));
            return;
        }

        const int maxRetries = 3;
        var retryDelayMs = 500;
        Exception? lastException = null;
        var attempt = 0;
        var attemptedFallback = false;
        var expectedEnvironmentFailure = false;

        while (attempt < maxRetries)
        {
            try
            {
                await AtomicFileWriter.WriteAllBytesAsync(_fileLocation.FilePath, xmlBytes);
                return;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                lastException = ex;
                expectedEnvironmentFailure = true;
                attempt++;

                // Only migrate to LocalAppData after in-place retries are exhausted; a
                // transient lock (antivirus/cloud sync) must not permanently move portable
                // settings out of the portable folder.
                if (IsPortableMode && attempt >= maxRetries && !attemptedFallback)
                {
                    attemptedFallback = true;
                    try
                    {
                        if (_fileLocation.TryFallbackToLocalAppData())
                        {
                            attempt = 0;
                            continue;
                        }
                    }
                    catch
                    {
                        // Fallback failed
                    }
                }

                if (attempt < maxRetries)
                {
                    await Task.Delay(retryDelayMs);
                    retryDelayMs *= 2;
                }
            }
            catch (Exception ex)
            {
                lastException = ex;
                expectedEnvironmentFailure = false;
                break;
            }
        }

        if (expectedEnvironmentFailure)
            _logger.Information(lastException, "Could not save settings.xml (expected environment condition)");
        else
            _logger.Error(lastException, "Error saving settings.xml");
        if (_messageBox != null) await _messageBox.ShowAsync(UserDialogRequest.Error("FailedToSaveSettings", "Error"));
    }
}