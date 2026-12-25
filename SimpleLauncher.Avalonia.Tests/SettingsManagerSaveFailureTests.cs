using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Moq;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.SettingsManager;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Bug #67097: a failed background settings save faulted the fire-and-forget task
///     and surfaced later as an unobserved task exception (SQLite 'attempt to write a
///     readonly database'). SaveAsync must observe and log the failure instead.
/// </summary>
public sealed class SettingsManagerSaveFailureTests : IDisposable
{
    private readonly IConfiguration _configuration = new ConfigurationBuilder().Build();

    private readonly string _testDirectory =
        Path.Combine(Path.GetTempPath(), $"SL_SaveFailure_{Guid.NewGuid():N}");

    /// <summary>Creates the isolated temporary directory used by each test.</summary>
    public SettingsManagerSaveFailureTests()
    {
        Directory.CreateDirectory(_testDirectory);
    }

    [Fact]
    public async Task SaveAsync_WhenDatabaseCannotBeWritten_DoesNotThrow()
    {
        // Point the unified database below a regular file, so creating its parent
        // "folder" (and therefore every save) fails deterministically.
        var blocker = Path.Combine(_testDirectory, "blocker");
        File.WriteAllText(blocker, "not a directory");
        UnifiedSettingsDatabase.DatabasePathOverride = Path.Combine(blocker, "settings.dat");

        try
        {
            using var settings = new SettingsManagerService(
                _configuration, TestDependencies.Logger().Object,
                TestDependencies.IdentityCredentialProtector(), null, true);
            settings.ThumbnailSize = 300;

            await settings.SaveAsync(); // must complete without throwing
        }
        finally
        {
            UnifiedTestDatabase.ClearRedirect();
        }
    }

    [Fact]
    public async Task SaveAsync_WhenCredentialProtectionFails_AbortsWithoutOverwritingStoredSecret()
    {
        var settingsXmlPath = Path.Combine(_testDirectory, "settings.xml");
        SettingsManagerService.SettingsFilePathOverride = settingsXmlPath;
        File.WriteAllText(settingsXmlPath,
            "<Settings><Application><RaApiKey>OLD-STORED-KEY</RaApiKey></Application></Settings>");

        var logger = new Mock<ILogger>();
        var protector = new Mock<ICredentialProtector>();
        protector.Setup(p => p.Protect(It.IsAny<string>()))
            .Throws(new CryptographicException("credential protection unavailable"));

        try
        {
            using var settings = new SettingsManagerService(_configuration, logger.Object, protector.Object);
            settings.RaApiKey = "NEW-PLAINTEXT-KEY";
            settings.ThumbnailSize = 300;

            await settings.SaveAsync();

            var saved = await File.ReadAllTextAsync(settingsXmlPath);
            Assert.Contains("<RaApiKey>OLD-STORED-KEY</RaApiKey>", saved, StringComparison.Ordinal);
            Assert.DoesNotContain("NEW-PLAINTEXT-KEY", saved, StringComparison.Ordinal);
            Assert.DoesNotContain("<ThumbnailSize>300</ThumbnailSize>", saved, StringComparison.Ordinal);
            logger.Verify(l => l.Warning(It.IsAny<Exception>(), It.IsAny<string>()), Times.Once);
            logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        }
        finally
        {
            SettingsManagerService.SettingsFilePathOverride = null;
        }
    }

    [Fact]
    public async Task SaveAsync_DatabaseCredentialProtectionFails_LeavesExistingStoredCredentialUntouched()
    {
        var dbPath = Path.Combine(_testDirectory, "settings.dat");
        UnifiedSettingsDatabase.DatabasePathOverride = dbPath;
        UnifiedSettingsDatabase.EnsureCreated(dbPath);
        UnifiedSettingsDatabase.SetAppSetting("RaApiKey", "OLD-STORED-KEY", dbPath);

        var logger = new Mock<ILogger>();
        var protector = new Mock<ICredentialProtector>();
        protector.Setup(p => p.Protect(It.IsAny<string>()))
            .Throws(new CryptographicException("credential protection unavailable"));

        try
        {
            using var settings = new SettingsManagerService(_configuration, logger.Object, protector.Object,
                useUnifiedDatabase: true);
            settings.RaApiKey = "NEW-PLAINTEXT-KEY";
            settings.ThumbnailSize = 300;

            await settings.SaveAsync();

            Assert.Equal("OLD-STORED-KEY", UnifiedSettingsDatabase.GetAppSetting("RaApiKey", dbPath));
            logger.Verify(l => l.Warning(It.IsAny<Exception>(), It.IsAny<string>()), Times.Once);
            logger.Verify(l => l.Error(It.IsAny<Exception>(), It.IsAny<string>()), Times.Never);
        }
        finally
        {
            UnifiedTestDatabase.ClearRedirect();
        }
    }

    /// <summary>Clears the database redirection and removes the temporary directory.</summary>
    public void Dispose()
    {
        UnifiedTestDatabase.ClearRedirect();
        try
        {
            if (Directory.Exists(_testDirectory))
                Directory.Delete(_testDirectory, true);
        }
        catch
        {
            // Best-effort cleanup
        }
    }
}