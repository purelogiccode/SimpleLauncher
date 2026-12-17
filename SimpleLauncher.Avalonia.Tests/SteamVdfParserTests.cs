using SimpleLauncher.Avalonia.Services.GameScan;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the SteamVdfParser for parsing Valve Data Format (VDF) files used by Steam.
/// </summary>
public class SteamVdfParserTests : IDisposable
{
    private readonly SteamVdfParser _parser = new();
    private readonly string _testDirectory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SteamVdfParserTests" /> class,
    ///     creating a temporary test directory.
    /// </summary>
    public SteamVdfParserTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"SL_VdfTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDirectory);
    }

    /// <summary>
    ///     Cleans up the temporary test directory.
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

    /// <summary>
    ///     Verifies that simple key-value pairs in a VDF file are parsed into the correct dictionary structure.
    /// </summary>
    [Fact]
    public void ParseSimpleKeyValuePairsReturnsCorrectDictionary()
    {
        var filePath = CreateVdfFile("""
                                     "AppState"
                                     {
                                         "appid"		"228980"
                                         "name"		"Steamworks Common Redistributables"
                                         "installdir"	"Steamworks Shared"
                                     }
                                     """);

        var result = _parser.Parse(filePath);

        Assert.NotNull(result);
        Assert.True(result.ContainsKey("AppState"));

        var appState = (Dictionary<string, object>)result["AppState"];
        Assert.Equal("228980", appState["appid"]);
        Assert.Equal("Steamworks Common Redistributables", appState["name"]);
        Assert.Equal("Steamworks Shared", appState["installdir"]);
    }

    /// <summary>
    ///     Verifies that nested dictionary blocks in VDF format are parsed with correct hierarchy.
    /// </summary>
    [Fact]
    public void ParseNestedDictionariesReturnsCorrectStructure()
    {
        var filePath = CreateVdfFile("""
                                     "root"
                                     {
                                         "level1"
                                         {
                                             "key"		"value"
                                         }
                                     }
                                     """);

        var result = _parser.Parse(filePath);

        var root = (Dictionary<string, object>)result["root"];
        var level1 = (Dictionary<string, object>)root["level1"];
        Assert.Equal("value", level1["key"]);
    }

    /// <summary>
    ///     Verifies that escaped quote characters in VDF values are unescaped properly.
    /// </summary>
    [Fact]
    public void ParseEscapedQuotesInValuesUnescapesCorrectly()
    {
        var filePath = CreateVdfFile("""
                                     "key"		"some \"quoted\" value"
                                     """);

        var result = _parser.Parse(filePath);

        Assert.Equal("some \"quoted\" value", result["key"].ToString());
    }

    /// <summary>
    ///     Verifies that escaped backslash characters in VDF values are preserved correctly.
    /// </summary>
    [Fact]
    public void ParseEscapedBackslashesUnescapesCorrectly()
    {
        // Use a path without \t to avoid the tab replacement in UnescapeVdfValue
        var filePath = CreateVdfFile("""
                                     "key"		"path\\of\\file"
                                     """);

        var result = _parser.Parse(filePath);

        Assert.Equal(@"path\of\file", result["key"].ToString());
    }

    /// <summary>
    ///     Verifies that Windows-style backslash paths in VDF values are preserved.
    /// </summary>
    [Fact]
    public void ParseWindowsBackslashPathsPreservesBackslashes()
    {
        var filePath = CreateVdfFile("""
                                     "installdir"		"C:\\games\\Steam"
                                     """);

        var result = _parser.Parse(filePath);

        Assert.Equal(@"C:\games\Steam", result["installdir"].ToString());
    }

    /// <summary>
    ///     Verifies that parsing an empty VDF file returns an empty dictionary.
    /// </summary>
    [Fact]
    public void ParseEmptyFileReturnsEmptyDictionary()
    {
        var filePath = Path.Combine(_testDirectory, "empty.vdf");
        File.WriteAllText(filePath, "");

        var result = _parser.Parse(filePath);

        Assert.NotNull(result);
        Assert.Empty(result);
    }

    /// <summary>
    ///     Verifies that parsing a non-existent file returns an empty dictionary.
    /// </summary>
    [Fact]
    public void ParseNonExistentFileReturnsEmptyDictionary()
    {
        var filePath = Path.Combine(_testDirectory, "nonexistent.vdf");

        var result = _parser.Parse(filePath);

        Assert.NotNull(result);
        Assert.Empty(result);
    }

    /// <summary>
    ///     Verifies that comment lines starting with // are ignored during parsing.
    /// </summary>
    [Fact]
    public void ParseCommentsAreIgnored()
    {
        var filePath = CreateVdfFile("""
                                     // This is a comment
                                     "key1"		"value1"
                                     // Another comment
                                     "key2"		"value2"
                                     """);

        var result = _parser.Parse(filePath);

        Assert.Equal("value1", result["key1"].ToString());
        Assert.Equal("value2", result["key2"].ToString());
        Assert.Equal(2, result.Count);
    }

    /// <summary>
    ///     Verifies that VDF dictionary key lookups are case-insensitive.
    /// </summary>
    [Fact]
    public void ParseIsCaseInsensitiveForKeys()
    {
        var filePath = CreateVdfFile("""
                                     "AppState"
                                     {
                                         "AppID"		"12345"
                                     }
                                     """);

        var result = _parser.Parse(filePath);

        var appState = (Dictionary<string, object>)result["AppState"];
        Assert.True(appState.ContainsKey("AppID"));
        Assert.True(appState.ContainsKey("appid"));
        Assert.True(appState.ContainsKey("APPID"));
    }

    /// <summary>
    ///     Verifies that escaped newline characters in VDF values are unescaped properly.
    /// </summary>
    [Fact]
    public void ParseNewlineEscapesInValuesUnescapesCorrectly()
    {
        var filePath = CreateVdfFile("""
                                     "key"		"line1\nline2"
                                     """);

        var result = _parser.Parse(filePath);

        Assert.Equal("line1\nline2", result["key"].ToString());
    }

    /// <summary>
    ///     Verifies that escaped tab characters in VDF values are unescaped properly.
    /// </summary>
    [Fact]
    public void ParseTabEscapesInValuesUnescapesCorrectly()
    {
        var filePath = CreateVdfFile("""
                                     "key"		"col1\tcol2"
                                     """);

        var result = _parser.Parse(filePath);

        Assert.Equal("col1\tcol2", result["key"].ToString());
    }

    /// <summary>
    ///     Verifies that Windows paths containing backslash-n/t-like segments survive escaping
    ///     (the old sequential Replace pass turned \new into a newline).
    /// </summary>
    [Fact]
    public void ParseWindowsPathWithNewAndTabSegmentsPreservesLiteralBackslashes()
    {
        var filePath = CreateVdfFile("""
                                     "installdir"		"D:\\new\\tools\\table"
                                     """);

        var result = _parser.Parse(filePath);

        Assert.Equal(@"D:\new\tools\table", result["installdir"].ToString());
    }

    /// <summary>
    ///     Verifies that unquoted keys and values (Source gameinfo.txt style) are parsed.
    /// </summary>
    [Fact]
    public void ParseUnquotedKeysAndValues()
    {
        var filePath = CreateVdfFile("""
                                     "GameInfo"
                                     {
                                         game "My Mod"
                                         FileSystem
                                         {
                                             SteamAppId 243730
                                         }
                                     }
                                     """);

        var result = _parser.Parse(filePath);

        var gameInfo = (Dictionary<string, object>)result["GameInfo"];
        Assert.Equal("My Mod", gameInfo["game"]);
        var fileSystem = (Dictionary<string, object>)gameInfo["FileSystem"];
        Assert.Equal("243730", fileSystem["SteamAppId"]);
    }

    /// <summary>
    ///     Verifies that inline braces/values on a single line are parsed.
    /// </summary>
    [Fact]
    public void ParseInlineBracesAndValues()
    {
        var filePath = CreateVdfFile("""
                                     "root" { "key" "value" nested { "a" "b" } }
                                     """);

        var result = _parser.Parse(filePath);

        var root = (Dictionary<string, object>)result["root"];
        Assert.Equal("value", root["key"]);
        var nested = (Dictionary<string, object>)root["nested"];
        Assert.Equal("b", nested["a"]);
    }

    private string CreateVdfFile(string content)
    {
        var filePath = Path.Combine(_testDirectory, $"{Guid.NewGuid():N}.vdf");
        File.WriteAllText(filePath, content);
        return filePath;
    }
}