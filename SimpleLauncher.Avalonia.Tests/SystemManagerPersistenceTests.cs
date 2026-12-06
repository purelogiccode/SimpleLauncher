using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.SystemConfiguration;
using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Avalonia-native system persistence tests. The WPF reference service was a mutable
///     ISystemManager with static XML helpers; the Avalonia service is DB-first, so these
///     tests exercise the same behaviours through <see cref="SystemManagerService" /> and
///     <see cref="SystemConfigurationWriterService" /> instead of copying the WPF API.
/// </summary>
[Collection(nameof(UsesDatabasePathOverride))]
public sealed class SystemManagerPersistenceTests : IDisposable
{
    private readonly IConfiguration _configuration;
    private readonly string _dbPath;
    private readonly ILogger _logger = TestDependencies.Logger().Object;
    private readonly string _tempRoot;

    public SystemManagerPersistenceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"SL_SystemPersist_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
        _dbPath = UnifiedTestDatabase.RedirectToTempDb(_tempRoot);

        _configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["SystemXmlPath"] = Path.Combine(_tempRoot, "system.xml")
            })
            .Build();
    }

    public void Dispose()
    {
        UnifiedTestDatabase.ClearRedirect();
        try
        {
            if (Directory.Exists(_tempRoot)) Directory.Delete(_tempRoot, true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static SystemManagerConfig CreateSystem(string name, string folder)
    {
        return new SystemManagerConfig
        {
            SystemName = name,
            SystemFolders = [folder],
            SystemImageFolder = folder + "_images",
            FileFormatsToSearch = [".zip", ".7z"],
            FileFormatsToLaunch = [".zip"],
            Emulators =
            [
                new Emulator
                {
                    EmulatorName = "MAME",
                    EmulatorLocation = @"C:\emu\mame.exe",
                    EmulatorParameters = "-rompath %SYSTEMFOLDER%",
                    ReceiveANotificationOnEmulatorError = true
                }
            ]
        };
    }

    private SystemConfigurationWriterService CreateWriter()
    {
        return new SystemConfigurationWriterService(_configuration, _logger, useUnifiedDatabase: true);
    }

    private SystemManagerService CreateManager()
    {
        return new SystemManagerService(_configuration);
    }

    private static void Seed(string dbPath, params SystemManagerConfig[] systems)
    {
        foreach (var system in systems)
            UnifiedSettingsDatabase.SaveSystem(system.SystemName, SystemConfigStore.Serialize(system), dbPath);
    }

    [Fact]
    public void LoadSystemsFromDatabase_ReturnsSeededSystemsSorted()
    {
        Seed(_dbPath, CreateSystem("NES", @"C:\roms\nes"), CreateSystem("Arcade", @"C:\roms\arcade"));

        var systems = SystemManagerService.LoadSystemsFromDatabase(_dbPath);

        Assert.Equal(["Arcade", "NES"], systems.Select(static s => s.SystemName), StringComparer.Ordinal);
        Assert.Equal(@"C:\roms\arcade", systems[0].SystemFolders[0]);
        Assert.Single(systems[0].Emulators);
    }

    [Fact]
    public async Task SaveSystemAsync_AddsNewSystem()
    {
        await CreateWriter().SaveSystemAsync(CreateSystem("Genesis", @"C:\roms\genesis"));

        var loaded = CreateManager().LoadSystems();

        var system = Assert.Single(loaded);
        Assert.Equal("Genesis", system.SystemName);
        Assert.Equal(@"C:\roms\genesis", system.SystemFolders[0]);
        Assert.Equal(2, system.FileFormatsToSearch.Count);
        Assert.Single(system.Emulators);
    }

    [Fact]
    public async Task SaveSystemAsync_UpdatesExistingSystem()
    {
        var writer = CreateWriter();
        await writer.SaveSystemAsync(CreateSystem("NES", @"C:\roms\nes"));
        await writer.SaveSystemAsync(CreateSystem("NES", @"D:\backup\nes"));

        var loaded = CreateManager().LoadSystems();

        var system = Assert.Single(loaded);
        Assert.Equal(@"D:\backup\nes", system.SystemFolders[0]);
    }

    [Fact]
    public async Task SaveSystemAsync_RenamesExistingSystem()
    {
        var writer = CreateWriter();
        await writer.SaveSystemAsync(CreateSystem("Old Name", @"C:\roms\arcade"));
        await writer.SaveSystemAsync(CreateSystem("New Name", @"C:\roms\arcade"), "Old Name");

        var loaded = CreateManager().LoadSystems();

        var system = Assert.Single(loaded);
        Assert.Equal("New Name", system.SystemName);
    }

    [Fact]
    public async Task DeleteSystemAsync_RemovesSystemAndKeepsOthers()
    {
        var writer = CreateWriter();
        await writer.SaveSystemAsync(CreateSystem("Arcade", @"C:\roms\arcade"));
        await writer.SaveSystemAsync(CreateSystem("NES", @"C:\roms\nes"));

        await writer.DeleteSystemAsync("Arcade");
        CreateManager().InvalidateCache();

        var loaded = CreateManager().LoadSystems();

        var system = Assert.Single(loaded);
        Assert.Equal("NES", system.SystemName);
    }

    [Fact]
    public async Task DeleteSystemAsync_UnknownSystem_IsNoOp()
    {
        var writer = CreateWriter();
        await writer.SaveSystemAsync(CreateSystem("NES", @"C:\roms\nes"));

        await writer.DeleteSystemAsync("Does Not Exist");

        Assert.Single(CreateManager().LoadSystems());
    }

    [Fact]
    public void GetSystem_IsCaseInsensitive()
    {
        Seed(_dbPath, CreateSystem("NES", @"C:\roms\nes"));

        var system = CreateManager().GetSystem("nes");

        Assert.NotNull(system);
        Assert.Equal("NES", system.SystemName);
    }

    [Fact]
    public void LoadSystemsFromPath_LegacyXml_LoadsFlagsAndEmulators()
    {
        var xmlPath = Path.Combine(_tempRoot, "legacy-system.xml");
        File.WriteAllText(xmlPath, """
            <SystemConfigs>
              <SystemConfig>
                <SystemName>Arcade</SystemName>
                <SystemFolders>
                  <SystemFolder>C:\roms\Arcade</SystemFolder>
                </SystemFolders>
                <SystemImageFolder>C:\images\Arcade</SystemImageFolder>
                <FileFormatsToSearch>
                  <FormatToSearch>.zip</FormatToSearch>
                </FileFormatsToSearch>
                <GroupByFolder>true</GroupByFolder>
                <DisableRecursiveSearch>true</DisableRecursiveSearch>
                <FileFormatsToLaunch>
                  <FormatToLaunch>.zip</FormatToLaunch>
                </FileFormatsToLaunch>
                <Emulators>
                  <Emulator>
                    <EmulatorName>MAME</EmulatorName>
                    <EmulatorLocation>C:\emu\mame.exe</EmulatorLocation>
                    <EmulatorParameters>-rompath %SYSTEMFOLDER%</EmulatorParameters>
                    <ReceiveANotificationOnEmulatorError>true</ReceiveANotificationOnEmulatorError>
                  </Emulator>
                </Emulators>
              </SystemConfig>
            </SystemConfigs>
            """);

        var systems = CreateManager().LoadSystemsFromPath(xmlPath);

        var system = Assert.Single(systems);
        Assert.Equal("Arcade", system.SystemName);
        Assert.True(system.GroupByFolder);
        Assert.True(system.DisableRecursiveSearch);
        Assert.Single(system.SystemFolders);
        Assert.Single(system.Emulators);
        Assert.Equal("MAME", system.Emulators[0].EmulatorName);
    }

    [Fact]
    public async Task SaveSystemAsync_RecreatesMissingDatabase()
    {
        File.Delete(_dbPath);

        await CreateWriter().SaveSystemAsync(CreateSystem("NES", @"C:\roms\nes"));

        Assert.True(File.Exists(_dbPath));
        Assert.Single(CreateManager().LoadSystems());
    }
}
