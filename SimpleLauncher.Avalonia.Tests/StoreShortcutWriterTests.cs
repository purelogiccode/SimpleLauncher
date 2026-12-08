using SimpleLauncher.Avalonia.Services.GameScan;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the shortcut writer used by the store scanners: URL shortcuts, POSIX shell
///     scripts (quoting, working directory, execute bit), command-line splitting and
///     sanitized file names.
/// </summary>
public sealed class StoreShortcutWriterTests : IDisposable
{
    private readonly string _roms = Path.Combine(Path.GetTempPath(),
        "sl-shortcuts-" + Guid.NewGuid().ToString("N"));

    public StoreShortcutWriterTests()
    {
        Directory.CreateDirectory(_roms);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_roms, true);
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public async Task WriteUrlAsync_CreatesAnInternetShortcutWithTheUrl()
    {
        var path = await StoreShortcutWriter.WriteUrlAsync(_roms, "Steam Game", "steam://run/42");

        Assert.Equal(Path.Combine(_roms, "Steam Game.url"), path);
        Assert.Equal("[InternetShortcut]\nURL=steam://run/42", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task WriteUrlAsync_RemovesTrademarksAndSanitizesTheName()
    {
        var path = await StoreShortcutWriter.WriteUrlAsync(_roms, "Game™: Deluxe?", "steam://run/1");

        Assert.Equal(Path.Combine(_roms, "Game_ Deluxe_.url"), path);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task WriteUrlAsync_OverwritesAnExistingShortcut()
    {
        var path = await StoreShortcutWriter.WriteUrlAsync(_roms, "Game", "steam://run/1");

        await StoreShortcutWriter.WriteUrlAsync(_roms, "Game", "steam://run/2");

        Assert.Equal("[InternetShortcut]\nURL=steam://run/2", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task WriteShellAsync_WritesAQuotedScriptWithWorkingDirectory()
    {
        var path = await StoreShortcutWriter.WriteShellAsync(_roms, "Game",
            "/games/My Game", ["/bin/game", "--flag", "value with space"]);

        Assert.Equal(Path.Combine(_roms, "Game.sh"), path);
        var content = await File.ReadAllTextAsync(path);
        var expected = string.Join("\n",
            "#!/bin/sh",
            "cd -- '/games/My Game' || exit 1",
            "exec '/bin/game' '--flag' 'value with space'",
            "");
        Assert.Equal(expected, content);
    }

    [Fact]
    public async Task WriteShellAsync_OmitsCdWhenNoWorkingDirectoryIsGiven()
    {
        var path = await StoreShortcutWriter.WriteShellAsync(_roms, "Game", "  ", ["/bin/game"]);

        var content = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("cd --", content);
        Assert.Contains("exec '/bin/game'", content);
    }

    [Fact]
    public async Task WriteShellAsync_QuotesEmbeddedSingleQuotes()
    {
        var path = await StoreShortcutWriter.WriteShellAsync(_roms, "Game", null, ["/bin/it's"]);

        var content = await File.ReadAllTextAsync(path);
        Assert.Contains("exec '/bin/it'\\''s'", content);
    }

    [Fact]
    public async Task WriteShellAsync_SetsTheExecuteBitOnUnix()
    {
        var path = await StoreShortcutWriter.WriteShellAsync(_roms, "Game", null, ["/bin/game"]);

        if (OperatingSystem.IsWindows()) return;
        var mode = File.GetUnixFileMode(path);
        Assert.True(mode.HasFlag(UnixFileMode.UserExecute));
        Assert.True(mode.HasFlag(UnixFileMode.GroupExecute));
        Assert.True(mode.HasFlag(UnixFileMode.OtherExecute));
    }

    [Fact]
    public async Task WriteCommandLineAsync_SplitsTheCommandLineIntoArguments()
    {
        var path = await StoreShortcutWriter.WriteCommandLineAsync(_roms, "Game", "/games",
            "/bin/game --fullscreen \"My Game.rom\"");

        var content = await File.ReadAllTextAsync(path);
        Assert.Contains("exec '/bin/game' '--fullscreen' 'My Game.rom'", content);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task WriteCommandLineAsync_EmptyCommandLine_Throws(string commandLine)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StoreShortcutWriter.WriteCommandLineAsync(_roms, "Game", null, commandLine));
    }

    [Fact]
    public void FileUrl_ReturnsAnAbsoluteFileUri()
    {
        var fullPath = Path.GetFullPath(Path.Combine(_roms, "My Game.rom"));

        var url = StoreShortcutWriter.FileUrl(fullPath);

        Assert.Equal(new Uri(fullPath).AbsoluteUri, url);
        Assert.StartsWith("file://", url, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("simple", "'simple'")]
    [InlineData("with space", "'with space'")]
    [InlineData("it's", "'it'\\''s'")]
    public void ShellQuote_UsesPosixSingleQuoteRules(string value, string expected)
    {
        Assert.Equal(expected, StoreShortcutWriter.ShellQuote(value));
    }

    [Fact]
    public void ShellQuote_NullBecomesAnEmptyQuotedArgument()
    {
        Assert.Equal("''", StoreShortcutWriter.ShellQuote(null!));
    }

    [Fact]
    public async Task WriteShellAsync_ReservedWindowsNameIsMadeSafe()
    {
        var path = await StoreShortcutWriter.WriteShellAsync(_roms, "CON", null, ["/bin/game"]);

        Assert.Equal(Path.Combine(_roms, "_CON_.sh"), path);
    }
}
