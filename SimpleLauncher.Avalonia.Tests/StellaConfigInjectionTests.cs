using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.InjectEmulatorConfig;
using SimpleLauncher.Core.Services.SettingsManager;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the Stella emulator configuration injection service that writes settings into a SQLite database.
/// </summary>
public class StellaConfigInjectionTests : IDisposable
{
    private readonly IConfiguration _configuration;
    private readonly ICredentialProtector _credentialProtector = TestDependencies.IdentityCredentialProtector();
    private readonly ILogger _logErrors = TestDependencies.Logger().Object;
    private readonly string _testDirectory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="StellaConfigInjectionTests" /> class,
    ///     creating a temporary test directory and configuration for each test.
    /// </summary>
    public StellaConfigInjectionTests()
    {
        _configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Urls:YouTubeSearch"] = "https://www.youtube.com/results?search_query=",
                ["Urls:IgdbSearch"] = "https://www.igdb.com/search?q="
            })
            .Build();

        TestEnvironment.EnsurePortableSettings();
        _testDirectory = Path.Combine(Path.GetTempPath(), $"SL_StellaTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDirectory);
    }

    /// <summary>
    ///     Cleans up the temporary test directory and restores the service provider mock.
    /// </summary>
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testDirectory))
                Directory.Delete(_testDirectory, true);
        }
        catch
        {
            // Best-effort cleanup
        }

        GC.SuppressFinalize(this);
    }

    private void CopySampleToEmuDir(string emulatorDirName, string sampleSubDir, string configFileName)
    {
        var emuDir = Path.Combine(_testDirectory, emulatorDirName);
        Directory.CreateDirectory(emuDir);

        var samplePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "samples", sampleSubDir, configFileName);
        var destPath = Path.Combine(emuDir, configFileName);
        File.Copy(samplePath, destPath);
    }

    private static string FakeEmulatorExePath(string emuDir)
    {
        return Path.Combine(emuDir, "stella.exe");
    }

    private SettingsManagerService CreateSettingsManager()
    {
        return new SettingsManagerService(_configuration, _logErrors, _credentialProtector);
    }

    private static Dictionary<string, string> ReadSqliteSettings(string dbPath)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT setting, value FROM settings";
        using var reader = command.ExecuteReader();
        while (reader.Read()) result[reader.GetString(0)] = reader.GetString(1);

        return result;
    }

    /// <summary>
    ///     Verifies that all Stella settings are correctly injected into the SQLite configuration database.
    /// </summary>
    [Fact]
    public void StellaInjectsSettingsCorrectly()
    {
        CopySampleToEmuDir("Stella", "Stella", "stella.sqlite3");

        var settings = CreateSettingsManager();
        settings.Stella.Fullscreen = true;
        settings.Stella.Vsync = false;
        settings.Stella.VideoDriver = "opengl";
        settings.Stella.CorrectAspect = true;
        settings.Stella.TvFilter = 3;
        settings.Stella.Scanlines = 50;
        settings.Stella.AudioEnabled = false;
        settings.Stella.AudioVolume = 75;
        settings.Stella.TimeMachine = true;
        settings.Stella.ConfirmExit = false;

        var emuDir = Path.Combine(_testDirectory, "Stella");
        StellaConfigurationService.InjectSettings(FakeEmulatorExePath(emuDir), settings, Log.Logger);

        var configPath = Path.Combine(emuDir, "stella.sqlite3");
        Assert.True(File.Exists(configPath));

        var values = ReadSqliteSettings(configPath);

        Assert.Equal("1", values["fullscreen"]);
        Assert.Equal("false", values["vsync"]);
        Assert.Equal("opengl", values["video"]);
        Assert.Equal("true", values["tia.correct_aspect"]);
        Assert.Equal("3", values["tv.filter"]);
        Assert.Equal("50", values["tv.scanlines"]);
        Assert.Equal("0", values["audio.enabled"]);
        Assert.Equal("75", values["audio.volume"]);
        Assert.Equal("1", values["dev.timemachine"]);
        Assert.Equal("0", values["confirmexit"]);
    }

    /// <summary>
    ///     Verifies that disabled boolean options are encoded as zero/false values in the database.
    /// </summary>
    [Fact]
    public void StellaDisabledOptionsUsesZeroValues()
    {
        CopySampleToEmuDir("Stella", "Stella", "stella.sqlite3");

        var settings = CreateSettingsManager();
        settings.Stella.Fullscreen = false;
        settings.Stella.Vsync = true;
        settings.Stella.CorrectAspect = false;
        settings.Stella.AudioEnabled = true;
        settings.Stella.TimeMachine = false;
        settings.Stella.ConfirmExit = true;

        var emuDir = Path.Combine(_testDirectory, "Stella");
        StellaConfigurationService.InjectSettings(FakeEmulatorExePath(emuDir), settings, Log.Logger);

        var configPath = Path.Combine(emuDir, "stella.sqlite3");
        var values = ReadSqliteSettings(configPath);

        Assert.Equal("0", values["fullscreen"]);
        Assert.Equal("true", values["vsync"]);
        Assert.Equal("false", values["tia.correct_aspect"]);
        Assert.Equal("1", values["audio.enabled"]);
        Assert.Equal("0", values["dev.timemachine"]);
        Assert.Equal("1", values["confirmexit"]);
    }

    /// <summary>
    ///     Verifies that a new configuration database is created from a sample when none exists.
    /// </summary>
    [Fact]
    public void StellaCreatesConfigFromSampleIfMissing()
    {
        var emuDir = Path.Combine(_testDirectory, "Stella");
        Directory.CreateDirectory(emuDir);

        var settings = CreateSettingsManager();
        settings.Stella.Fullscreen = true;
        settings.Stella.VideoDriver = "sdl";
        settings.Stella.AudioVolume = 50;

        StellaConfigurationService.InjectSettings(FakeEmulatorExePath(emuDir), settings, Log.Logger);

        var configPath = Path.Combine(emuDir, "stella.sqlite3");
        Assert.True(File.Exists(configPath));

        var values = ReadSqliteSettings(configPath);
        Assert.Equal("1", values["fullscreen"]);
        Assert.Equal("sdl", values["video"]);
        Assert.Equal("50", values["audio.volume"]);
    }

    /// <summary>
    ///     Verifies that re-injecting settings overwrites existing values in the database.
    /// </summary>
    [Fact]
    public void StellaUpsertOverwritesExistingValues()
    {
        CopySampleToEmuDir("Stella", "Stella", "stella.sqlite3");

        var settings1 = CreateSettingsManager();
        settings1.Stella.Fullscreen = false;
        settings1.Stella.AudioVolume = 25;

        var emuDir = Path.Combine(_testDirectory, "Stella");
        StellaConfigurationService.InjectSettings(FakeEmulatorExePath(emuDir), settings1, Log.Logger);

        var configPath = Path.Combine(emuDir, "stella.sqlite3");
        var values1 = ReadSqliteSettings(configPath);
        Assert.Equal("0", values1["fullscreen"]);
        Assert.Equal("25", values1["audio.volume"]);

        // Inject again with different values
        var settings2 = CreateSettingsManager();
        settings2.Stella.Fullscreen = true;
        settings2.Stella.AudioVolume = 100;

        StellaConfigurationService.InjectSettings(FakeEmulatorExePath(emuDir), settings2, Log.Logger);

        var values2 = ReadSqliteSettings(configPath);
        Assert.Equal("1", values2["fullscreen"]);
        Assert.Equal("100", values2["audio.volume"]);
    }

    /// <summary>
    ///     Verifies the observed encoding differences where some booleans use 1/0 and others use true/false.
    /// </summary>
    [Fact]
    public void StellaBooleanEncodingIsInconsistent()
    {
        CopySampleToEmuDir("Stella", "Stella", "stella.sqlite3");

        var settings = CreateSettingsManager();
        settings.Stella.Fullscreen = true;
        settings.Stella.Vsync = true;
        settings.Stella.CorrectAspect = true;
        settings.Stella.AudioEnabled = true;
        settings.Stella.TimeMachine = true;
        settings.Stella.ConfirmExit = true;

        var emuDir = Path.Combine(_testDirectory, "Stella");
        StellaConfigurationService.InjectSettings(FakeEmulatorExePath(emuDir), settings, Log.Logger);

        var configPath = Path.Combine(emuDir, "stella.sqlite3");
        var values = ReadSqliteSettings(configPath);

        // fullscreen, audio.enabled, dev.timemachine, confirmexit use "1"/"0"
        Assert.Equal("1", values["fullscreen"]);
        Assert.Equal("1", values["audio.enabled"]);
        Assert.Equal("1", values["dev.timemachine"]);
        Assert.Equal("1", values["confirmexit"]);

        // vsync, tia.correct_aspect use "true"/"false"
        Assert.Equal("true", values["vsync"]);
        Assert.Equal("true", values["tia.correct_aspect"]);
    }
}