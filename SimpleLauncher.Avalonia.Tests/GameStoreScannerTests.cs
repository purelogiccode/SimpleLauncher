using SimpleLauncher.Avalonia.Services.GameScan;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression tests for the Windows storefront scanners, focused on the rules that
///     SimpleLauncher shares with Playnite's library plugins: Steam install state, Epic
///     manifest categories and launch URLs, GOG play tasks and itch manifest actions.
/// </summary>
public class GameStoreScannerTests : IDisposable
{
    private readonly string _testRoot =
        Path.Combine(Path.GetTempPath(), $"SL_StoreScanner_{Guid.NewGuid():N}");

    public GameStoreScannerTests()
    {
        Directory.CreateDirectory(_testRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testRoot)) Directory.Delete(_testRoot, true);
        }
        catch
        {
            // Best-effort cleanup
        }
    }

    [Fact]
    public void Steam_Manifest_UsesStateFlagsAndUserConfigName()
    {
        var manifestPath = Path.Combine(_testRoot, "appmanifest_123.acf");
        File.WriteAllText(manifestPath, """
                                        "AppState"
                                        {
                                            "appid" "123"
                                            "name" "Test Game™"
                                            "installdir" "Test Game"
                                            "StateFlags" "6"
                                            "UserConfig"
                                            {
                                                "name" "Custom Name"
                                            }
                                        }
                                        """);

        var parser = new SteamVdfParser();
        var data = parser.Parse(manifestPath);
        var appState = Assert.IsType<Dictionary<string, object>>(data["AppState"]);

        Assert.True(ScanSteamGames.IsFullyInstalled((string)appState["StateFlags"]));
        Assert.Equal("Test Game™", ScanSteamGames.GetManifestName(appState));
        Assert.Equal("Test Game", StoreGameName.RemoveTrademarks(" Test Game™ "));
    }

    [Fact]
    public void Steam_Manifest_UserConfigNameIsFallback()
    {
        var appState = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["UserConfig"] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["name"] = "Custom Name"
            }
        };

        Assert.Equal("Custom Name", ScanSteamGames.GetManifestName(appState));
    }

    [Theory]
    [InlineData("4", true)]
    [InlineData("6", true)] // FullyInstalled + UpdateRequired
    [InlineData("0", false)]
    [InlineData("2", false)] // UpdateRequired only
    [InlineData("", false)]
    [InlineData("not-a-number", false)]
    public void Steam_StateFlags_RequireFullyInstalled(string stateFlags, bool expected)
    {
        Assert.Equal(expected, ScanSteamGames.IsFullyInstalled(stateFlags));
    }

    [Fact]
    public void Steam_InstallDirectory_RejectsSoundtracksAndMissingFolders()
    {
        var steamApps = Path.Combine(_testRoot, "library", "steamapps");
        var common = Path.Combine(steamApps, "common", "Game");
        Directory.CreateDirectory(common);

        // The scanner passes the library's steamapps folder as the base.
        Assert.True(ScanSteamGames.TryGetSteamInstallDirectory(steamApps, "Game", out var installPath));
        Assert.Equal(common, installPath);

        Directory.CreateDirectory(Path.Combine(steamApps, "music", "Soundtrack"));
        Assert.False(ScanSteamGames.TryGetSteamInstallDirectory(steamApps, "Soundtrack", out _));
        Assert.False(ScanSteamGames.TryGetSteamInstallDirectory(steamApps, "Missing", out _));
    }

    [Fact]
    public void Steam_LibraryFolders_IgnoreNonNumericLegacyKeys()
    {
        var vdf = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["libraryfolders"] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["0"] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["path"] = @"D:\Steam"
                },
                ["1"] = @"E:\Steam",
                ["TimeNextStatsReport"] = "123456789",
                ["ContentStatsID"] = "987654321"
            }
        };

        var folders = ScanSteamGames.GetSteamLibraryFolders(vdf, @"C:\Steam");

        Assert.Contains(Path.Combine(@"D:\Steam", "steamapps"), folders, StringComparer.Ordinal);
        Assert.Contains(Path.Combine(@"E:\Steam", "steamapps"), folders, StringComparer.Ordinal);
        Assert.DoesNotContain(folders, folder => folder.Contains("123456789", StringComparison.Ordinal));
        Assert.DoesNotContain(folders, folder => folder.Contains("987654321", StringComparison.Ordinal));
    }

    [Fact]
    public void Epic_Manifest_FiltersDlcPluginsAndEngineEntries()
    {
        Assert.True(ScanEpicGames.IsGameManifest(new ScanEpicGames.EpicManifest
        {
            AppName = "Game",
            AppCategories = ["games", "applications"]
        }));

        Assert.False(ScanEpicGames.IsGameManifest(new ScanEpicGames.EpicManifest
        {
            AppName = "Dlc",
            AppCategories = ["addons"]
        }));

        Assert.True(ScanEpicGames.IsGameManifest(new ScanEpicGames.EpicManifest
        {
            AppName = "LaunchableAddon",
            AppCategories = ["addons", "addons/launchable"]
        }));

        Assert.False(ScanEpicGames.IsGameManifest(new ScanEpicGames.EpicManifest
        {
            AppName = "Plugin",
            AppCategories = ["plugins/engine"]
        }));

        Assert.False(ScanEpicGames.IsGameManifest(new ScanEpicGames.EpicManifest
        {
            AppName = "UnrealAsset",
            CompatibleApps = ["UE_5.4"]
        }));

        Assert.False(ScanEpicGames.IsGameManifest(new ScanEpicGames.EpicManifest
        {
            AppName = "DlcByMainGame",
            MainGameAppName = "Game"
        }));
    }

    [Fact]
    public void Epic_LaunchUrl_IncludesCatalogIdentityWhenAvailable()
    {
        Assert.Equal(
            "com.epicgames.launcher://apps/ns%3Acatalog%3Aapp?action=launch&silent=true",
            ScanEpicGames.BuildLaunchUrl("app", "ns", "catalog"));

        Assert.Equal(
            "com.epicgames.launcher://apps/app?action=launch&silent=true",
            ScanEpicGames.BuildLaunchUrl("app", null, null));
    }

    [Fact]
    public void Gog_FileTask_PreservesArgumentsAndWorkingDirectory()
    {
        var installDir = Path.Combine(_testRoot, "gog");
        Directory.CreateDirectory(Path.Combine(installDir, "bin"));
        File.WriteAllText(Path.Combine(installDir, "bin", "game.exe"), "test");

        var gameInfo = new GogGameInfo
        {
            GameId = "1",
            RootGameId = "1",
            PlayTasks =
            [
                new GogPlayTask
                {
                    IsPrimary = true,
                    Type = "FileTask",
                    Path = "bin/game.exe",
                    WorkingDir = "bin",
                    Arguments = "--fullscreen"
                }
            ]
        };

        var launch = ScanGogGames.BuildLaunchShortcut(gameInfo, installDir);

        Assert.True(launch.HasValue);
        Assert.Equal(".bat", launch.Value.Extension);
        Assert.Contains("cd /d", launch.Value.Content);
        Assert.Contains("start \"\" \"game.exe\" --fullscreen", launch.Value.Content);
        Assert.Equal(Path.Combine(installDir, "bin", "game.exe"), launch.Value.ExecutablePath);
    }

    [Fact]
    public void Gog_UrlTask_ProducesInternetShortcut()
    {
        var gameInfo = new GogGameInfo
        {
            GameId = "1",
            RootGameId = "1",
            PlayTasks =
            [
                new GogPlayTask
                {
                    IsPrimary = true,
                    Type = "URLTask",
                    Link = "https://example.test/game"
                }
            ]
        };

        var launch = ScanGogGames.BuildLaunchShortcut(gameInfo, _testRoot);

        Assert.True(launch.HasValue);
        Assert.Equal(".url", launch.Value.Extension);
        Assert.Contains("URL=https://example.test/game", launch.Value.Content);
    }

    [Fact]
    public void Gog_NoPrimaryTask_IsNotLaunchable()
    {
        var gameInfo = new GogGameInfo
        {
            GameId = "1",
            PlayTasks =
            [
                new GogPlayTask
                {
                    IsPrimary = false,
                    Type = "FileTask",
                    Path = "game.exe"
                }
            ]
        };

        Assert.False(ScanGogGames.BuildLaunchShortcut(gameInfo, _testRoot).HasValue);
    }

    [Fact]
    public void Steam_GoldSrcLibList_ReadsQuotedValues()
    {
        var libListPath = Path.Combine(_testRoot, "liblist.gam");
        File.WriteAllText(libListPath, """
                                        game "Half-Life: Opposing Force"
                                        developer "Gearbox Software"
                                        type "singleplayer_only"
                                        """);

        Assert.Equal("Half-Life: Opposing Force",
            ScanSteamGames.ReadLibListValue(libListPath, "game"));
        Assert.Equal("Gearbox Software", ScanSteamGames.ReadLibListValue(libListPath, "developer"));
        Assert.Null(ScanSteamGames.ReadLibListValue(libListPath, "missing"));
    }

    [Fact]
    public void BattleNet_ProductDb_ParsesProductsMissingFromTheRegistry()
    {
        // InstalledProductInfo { InternalId = "wow", ProductId = "WoW", Data.Path = ... }
        var installData = EncodeString(1, @"C:\Games\WoW");
        var item = Concat(
            EncodeString(1, "wow"),
            EncodeString(2, "WoW"),
            EncodeMessage(3, installData));
        var root = EncodeMessage(1, item);

        var products = BattleNetProductDbReader.Parse(root);

        var product = Assert.Single(products);
        Assert.Equal("wow", product.InternalId);
        Assert.Equal("WoW", product.ProductId);
        Assert.Equal(@"C:\Games\WoW", product.InstallPath);
    }

    private static byte[] EncodeString(int field, string value)
    {
        return EncodeMessage(field, System.Text.Encoding.UTF8.GetBytes(value));
    }

    private static byte[] EncodeMessage(int field, byte[] payload)
    {
        var bytes = new List<byte> { (byte)((field << 3) | 2), (byte)payload.Length };
        bytes.AddRange(payload);
        return bytes.ToArray();
    }

    private static byte[] Concat(params byte[][] parts)
    {
        return parts.SelectMany(static part => part).ToArray();
    }

    [Fact]
    public void Itch_PlayAction_IsPreferredAndArgumentsArePreserved()
    {
        var actions = ScanItchioGames.ParseActions(
        [
            "[[actions]]",
            "name = \"editor\"",
            "path = \"editor.exe\"",
            "[[actions]]",
            "name = \"play\"",
            "path = \"game.exe\"",
            "args = [\"--fullscreen\", \"two words\"]"
        ]);

        Assert.Equal(2, actions.Count);
        var play = Assert.Single(actions,
            action => string.Equals(action.Name, "play", StringComparison.Ordinal));
        Assert.Equal("game.exe", play.Path);
        Assert.Equal("--fullscreen \"two words\"", play.Arguments);
    }

    [Fact]
    public void Itch_UrlAction_IsParsed()
    {
        var actions = ScanItchioGames.ParseActions(
        [
            "[[actions]]",
            "name = \"play\"",
            "path = \"https://example.test/game\""
        ]);

        var play = Assert.Single(actions);
        Assert.Equal("https://example.test/game", play.Path);
    }
}
