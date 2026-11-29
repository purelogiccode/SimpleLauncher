using System.Buffers.Binary;
using System.Text;
using Microsoft.Data.Sqlite;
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
    public void Linux_DesktopEntry_IsGameAndFieldCodesAreRemoved()
    {
        var entry = ScanLinuxDesktopGames.Parse("""
                                                [Desktop Entry]
                                                Type=Application
                                                Name=Example Game
                                                Exec=/opt/example/game --fullscreen %U
                                                Path=/opt/example
                                                Categories=Game;ActionGame;
                                                Terminal=false
                                                """);

        Assert.True(entry.HasValue);
        Assert.Equal("Example Game", entry.Value.Name);
        Assert.Equal("/opt/example/game --fullscreen", entry.Value.Exec);
        Assert.Equal("/opt/example", entry.Value.WorkingDirectory);

        Assert.False(ScanLinuxDesktopGames.Parse("""
                                                 [Desktop Entry]
                                                 Type=Application
                                                 Name=Text Editor
                                                 Exec=editor %F
                                                 Categories=Utility;
                                                 """).HasValue);
    }

    [Fact]
    public void Heroic_InstalledJson_SkipsDlcAndReadsArrayOrObject()
    {
        const string arrayJson = """
                                 [
                                   {"app_name":"EpicGame","title":"Epic Game","install_path":"/games/epic"},
                                   {"app_name":"Dlc","title":"DLC","is_dlc":true,"install_path":"/games/dlc"}
                                 ]
                                 """;
        var arrayGames = ScanHeroicGames.ParseInstalledGames(arrayJson, "legendary");
        var arrayGame = Assert.Single(arrayGames);
        Assert.Equal("EpicGame", arrayGame.AppId);
        Assert.Equal("Epic Game", arrayGame.Title);
        Assert.Equal("legendary", arrayGame.Runner);

        const string objectJson = """
                                  {
                                    "gog-game": {"id":"gog-game","name":"GOG Game","path":"/games/gog"}
                                  }
                                  """;
        var objectGames = ScanHeroicGames.ParseInstalledGames(objectJson, "gog");
        var objectGame = Assert.Single(objectGames);
        Assert.Equal("gog-game", objectGame.AppId);
        Assert.Equal("GOG Game", objectGame.Title);
    }

    [Fact]
    public void Mac_InfoPlist_CategoryAndGogMarkerAreRecognized()
    {
        var info = ScanMacApplications.ParseInfoPlistJson("""
                                                          {"CFBundleIdentifier":"com.example.game","CFBundleName":"Example Game","LSApplicationCategoryType":"public.app-category.games"}
                                                          """, "/Applications/Example Game.app");
        Assert.True(info.HasValue);
        Assert.True(info.Value.IsGame);
        Assert.Equal("Example Game", info.Value.Name);

        var utility = ScanMacApplications.ParseInfoPlistJson("""
                                                             {"CFBundleName":"Utility","LSApplicationCategoryType":"public.app-category.utilities"}
                                                             """, "/Applications/Utility.app");
        Assert.True(utility.HasValue);
        Assert.False(utility.Value.IsGame);

        var app = Path.Combine(_testRoot, "Gog Game.app");
        Directory.CreateDirectory(Path.Combine(app, "Contents", "Resources"));
        File.WriteAllText(Path.Combine(app, "Contents", "Resources", "goggame-1.info"), "{}");
        Assert.True(ScanMacGogGames.HasGogMarker(app));
    }

    [Fact]
    public void Mac_EpicManifest_PrefersAppBundleThenCatalogUrl()
    {
        var appDir = Path.Combine(_testRoot, "Epic Game", "Epic Game.app");
        Directory.CreateDirectory(appDir);

        var manifest = new ScanEpicGames.EpicManifest
        {
            AppName = "EpicGame",
            DisplayName = "Epic Game",
            InstallLocation = Path.Combine(_testRoot, "Epic Game"),
            LaunchExecutable = "Epic Game.app/Contents/MacOS/Epic Game",
            CatalogItemId = "catalog"
        };

        var url = ScanMacEpicGames.BuildLaunchUrl(manifest, manifest.InstallLocation);
        Assert.Equal(StoreShortcutWriter.FileUrl(appDir), url);

        manifest.LaunchExecutable = "EpicGame.exe";
        url = ScanMacEpicGames.BuildLaunchUrl(manifest, manifest.InstallLocation);
        Assert.Equal(
            "com.epicgames.launcher://apps/catalog%3AEpicGame?action=launch&silent=true", url);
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
        return EncodeMessage(field, Encoding.UTF8.GetBytes(value));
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

    [Fact]
    public void Itch_PlayActionFallsBackToFirstUsableAction()
    {
        var actions = ScanItchioGames.ParseActions(
        [
            "[[actions]]",
            "name = \"editor\"",
            "path = \"editor.exe\"",
            "[[actions]]",
            "name = \"play\"",
            "path = \"\""
        ]);

        var selected = ScanItchioGames.SelectPlayAction(actions);
        Assert.True(selected.HasValue);
        Assert.Equal("editor.exe", selected.Value.Path);
    }

    [Fact]
    public void Itch_ButlerDatabase_ReadsGamesToolsAndCustomLocations()
    {
        var databasePath = Path.Combine(_testRoot, "butler.db");
        var libraryRoot = Path.Combine(_testRoot, "itch-library");
        var standardGame = Path.Combine(libraryRoot, "GameOne");
        var customGame = Path.Combine(libraryRoot, "CustomTool");
        var soundtrack = Path.Combine(libraryRoot, "Soundtrack");
        Directory.CreateDirectory(standardGame);
        Directory.CreateDirectory(customGame);
        Directory.CreateDirectory(soundtrack);

        using (var connection = new SqliteConnection($"Data Source={databasePath}"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                                  CREATE TABLE games (id INTEGER PRIMARY KEY, title TEXT, classification TEXT);
                                  CREATE TABLE install_locations (id TEXT PRIMARY KEY, path TEXT);
                                  CREATE TABLE caves (
                                      id TEXT PRIMARY KEY,
                                      game_id INTEGER,
                                      install_location_id TEXT,
                                      install_folder_name TEXT,
                                      custom_install_folder TEXT,
                                      morphing INTEGER DEFAULT 0
                                  );
                                  INSERT INTO games VALUES
                                      (1, 'Game One', 'game'),
                                      (2, 'Custom Tool', 'tool'),
                                      (3, 'Soundtrack', 'soundtrack'),
                                      (4, 'Missing Game', 'game');
                                  INSERT INTO install_locations VALUES ('default', 'REPLACE_ROOT');
                                  INSERT INTO caves VALUES
                                      ('cave-1', 1, 'default', 'GameOne', NULL, 0),
                                      ('cave-2', 2, NULL, NULL, 'REPLACE_CUSTOM', 0),
                                      ('cave-3', 3, 'default', 'Soundtrack', NULL, 0),
                                      ('cave-4', 4, NULL, NULL, 'REPLACE_MISSING', 0);
                                  """;
            command.CommandText = command.CommandText
                .Replace("REPLACE_ROOT", libraryRoot.Replace("'", "''"), StringComparison.Ordinal)
                .Replace("REPLACE_CUSTOM", customGame.Replace("'", "''"), StringComparison.Ordinal)
                .Replace("REPLACE_MISSING", Path.Combine(libraryRoot, "Missing").Replace("'", "''"),
                    StringComparison.Ordinal);
            command.ExecuteNonQuery();
        }

        var caves = ScanItchioGames.ReadCaves(databasePath, new LoggerConfiguration().CreateLogger());

        Assert.Equal(2, caves.Count);
        Assert.Contains(caves, cave =>
            string.Equals(cave.GameId, "1", StringComparison.Ordinal) &&
            string.Equals(cave.InstallFolder, standardGame, StringComparison.Ordinal));
        Assert.Contains(caves, cave =>
            string.Equals(cave.GameId, "2", StringComparison.Ordinal) &&
            string.Equals(cave.InstallFolder, customGame, StringComparison.Ordinal));
    }

    [Fact]
    public void CrossOver_ShortcutTarget_IsMappedIntoBottle()
    {
        var bottle = Path.Combine(_testRoot, "Bottle");
        var target = Path.Combine(bottle, "drive_c", "Games", "Example", "Example.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        var windowsPath = Encoding.Unicode.GetBytes(@"C:\Games\Example\Example.exe");
        var shortcut = new byte[32].Concat(windowsPath).Concat(new byte[] { 0, 0 }).ToArray();

        Assert.Equal(target, ScanCrossOverGames.TryReadShortcutTarget(shortcut, bottle));

        var outsideBottle = Encoding.Unicode.GetBytes(@"C:\..\Outside.exe");
        Assert.Null(ScanCrossOverGames.TryReadShortcutTarget(
            new byte[32].Concat(outsideBottle).Concat(new byte[] { 0, 0 }).ToArray(), bottle));
    }

    [Fact]
    public void Epic_IncompleteInstall_IsNotImported()
    {
        var manifest = new ScanEpicGames.EpicManifest
        {
            AppName = "PausedGame",
            DisplayName = "Paused Game",
            IsIncompleteInstall = true
        };

        Assert.False(ScanEpicGames.IsGameManifest(manifest));
    }

    [Fact]
    public void Steam_NonSteamShortcuts_ParseBinaryVdfAndSkipHiddenEntries()
    {
        var data = new List<byte>();

        // Root "shortcuts" object.
        data.Add(0x00);
        data.AddRange(Encoding.UTF8.GetBytes("shortcuts"));
        data.Add(0x00);

        // Entry "0": visible non-Steam game.
        data.Add(0x00);
        data.AddRange(Encoding.UTF8.GetBytes("0"));
        data.Add(0x00);
        data.AddRange(BinaryInt32(unchecked(-123456), "appid"));
        data.AddRange(BinaryString("AppName", "Non-Steam Game"));
        data.AddRange(BinaryString("Exe", @"""C:\Games\NonSteam\Game.exe"""));
        data.AddRange(BinaryString("StartDir", @"C:\Games\NonSteam"));
        data.Add(0x08);

        // Entry "1": hidden entries are not launchable games.
        data.Add(0x00);
        data.AddRange(Encoding.UTF8.GetBytes("1"));
        data.Add(0x00);
        data.AddRange(BinaryInt32(42, "appid"));
        data.AddRange(BinaryInt32(1, "IsHidden"));
        data.AddRange(BinaryString("AppName", "Hidden Game"));
        data.Add(0x08);

        data.Add(0x08); // End "shortcuts"
        data.Add(0x08); // End root

        var shortcuts = ScanSteamShortcuts.ParseShortcuts(data.ToArray());

        var shortcut = Assert.Single(shortcuts);
        Assert.Equal(unchecked((uint)-123456).ToString(), shortcut.AppId);
        Assert.Equal("Non-Steam Game", shortcut.Name);
        Assert.Equal(@"C:\Games\NonSteam\Game.exe", shortcut.Executable);
        Assert.Equal(@"C:\Games\NonSteam", shortcut.StartDirectory);

        // A shortcut is a 64-bit Steam game id: 32-bit app id + GameTypeShortcut.
        Assert.Equal("18446213834260611072", ScanSteamShortcuts.BuildRunGameId(shortcut.AppId));
    }

    [Fact]
    public void CrossOver_RealShellLink_IsParsed()
    {
        if (!OperatingSystem.IsWindows()) return;
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return;

        var bottle = Path.Combine(_testRoot, "Bottle");
        var target = Path.Combine(bottle, "drive_c", "Games", "Example", "Example.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var shortcutPath = Path.Combine(_testRoot, "Example.lnk");

        var shell = Activator.CreateInstance(shellType)!;
        try
        {
            dynamic shellObject = shell;
            dynamic link = shellObject.CreateShortcut(shortcutPath);
            link.TargetPath = @"C:\Games\Example\Example.exe";
            link.WorkingDirectory = @"C:\Games\Example";
            link.Save();
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }

        Assert.True(File.Exists(shortcutPath));
        // WScript.Shell stores the target in an IDList-only shortcut; the parser returns the
        // target directory, and ScanStartMenuShortcuts resolves the executable inside it.
        Assert.Equal(Path.Combine(bottle, "drive_c", "Games", "Example"),
            ScanCrossOverGames.TryReadShortcutTarget(File.ReadAllBytes(shortcutPath), bottle, shortcutPath));
    }

    [Fact]
    public void CrossOver_ShellLink_ReadsAnsiLinkInfo()
    {
        var bottle = Path.Combine(_testRoot, "Bottle");
        var target = Path.Combine(bottle, "drive_c", "Games", "Example", "Example.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        var shortcut = BuildShellLinkWithLinkInfo(@"C:\Games\Example\", "Example.exe");

        Assert.Equal(target, ScanCrossOverGames.TryReadShortcutTarget(shortcut, bottle));
    }

    [Fact]
    public void CrossOver_ShellLink_ReadsRelativePathStringData()
    {
        var bottle = Path.Combine(_testRoot, "Bottle");
        var target = Path.Combine(bottle, "drive_c", "Games", "Example", "Example.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var shortcutPath = Path.Combine(bottle, "drive_c", "Start Menu", "Example.lnk");

        var shortcut = BuildShellLinkWithRelativePath(@"..\Games\Example\Example.exe");

        Assert.Equal(target, ScanCrossOverGames.TryReadShortcutTarget(shortcut, bottle, shortcutPath));
    }

    private static byte[] BuildShellLinkWithLinkInfo(string basePath, string suffix)
    {
        const int linkInfoHeaderSize = 0x1C;
        var baseBytes = Encoding.Latin1.GetBytes(basePath);
        var suffixBytes = Encoding.Latin1.GetBytes(suffix);
        var localBaseOffset = linkInfoHeaderSize;
        var commonSuffixOffset = localBaseOffset + baseBytes.Length + 1;
        var linkInfoSize = commonSuffixOffset + suffixBytes.Length + 1;

        var linkInfo = new List<byte>();
        var intBuffer = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(intBuffer, linkInfoSize);
        linkInfo.AddRange(intBuffer);
        BinaryPrimitives.WriteInt32LittleEndian(intBuffer, linkInfoHeaderSize);
        linkInfo.AddRange(intBuffer);
        BinaryPrimitives.WriteInt32LittleEndian(intBuffer, 1); // VolumeIDAndLocalBasePath
        linkInfo.AddRange(intBuffer);
        BinaryPrimitives.WriteInt32LittleEndian(intBuffer, 0); // VolumeIDOffset
        linkInfo.AddRange(intBuffer);
        BinaryPrimitives.WriteInt32LittleEndian(intBuffer, localBaseOffset);
        linkInfo.AddRange(intBuffer);
        BinaryPrimitives.WriteInt32LittleEndian(intBuffer, 0); // CommonNetworkRelativeLinkOffset
        linkInfo.AddRange(intBuffer);
        BinaryPrimitives.WriteInt32LittleEndian(intBuffer, commonSuffixOffset);
        linkInfo.AddRange(intBuffer);
        linkInfo.AddRange(baseBytes);
        linkInfo.Add(0);
        linkInfo.AddRange(suffixBytes);
        linkInfo.Add(0);

        var header = new byte[0x4C];
        BinaryPrimitives.WriteInt32LittleEndian(header, 0x4C);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), 0x02); // HasLinkInfo
        return [..header, ..linkInfo];
    }

    private static byte[] BuildShellLinkWithRelativePath(string relativePath)
    {
        var header = new byte[0x4C];
        BinaryPrimitives.WriteInt32LittleEndian(header, 0x4C);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), 0x08 | 0x80); // RelativePath + Unicode

        var stringData = new List<byte>();
        var stringBytes = Encoding.Unicode.GetBytes(relativePath);
        var countBuffer = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(countBuffer, (ushort)relativePath.Length);
        stringData.AddRange(countBuffer);
        stringData.AddRange(stringBytes);
        return [..header, ..stringData];
    }

    private static byte[] BinaryString(string key, string value)
    {
        return [0x01, ..Encoding.UTF8.GetBytes(key), 0, ..Encoding.UTF8.GetBytes(value), 0];
    }

    private static byte[] BinaryInt32(int value, string key)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return [0x02, ..Encoding.UTF8.GetBytes(key), 0, ..bytes];
    }
}
