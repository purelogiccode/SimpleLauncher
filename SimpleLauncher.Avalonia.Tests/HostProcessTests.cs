using System.Text;
using SimpleLauncher.Avalonia.Services.GameLauncher;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     BUG-70992 regression tests: <see cref="System.Diagnostics.ProcessStartInfo.StandardOutputEncoding" />
///     and <see cref="System.Diagnostics.ProcessStartInfo.StandardErrorEncoding" /> may only be set
///     when the matching stream is redirected. Setting them unconditionally made
///     <c>Process.Start</c> throw <see cref="InvalidOperationException" /> for every non-redirected
///     launch (macOS <c>.url</c> shortcuts, Linux shell shortcuts).
/// </summary>
public class HostProcessTests
{
    /// <summary>
    ///     Verifies that a non-redirected launch leaves the encoding properties unset.
    /// </summary>
    [Fact]
    public void Create_WithoutOutputRedirection_DoesNotSetStandardEncodings()
    {
        var startInfo = HostProcess.Create("/usr/bin/open", "", "/tmp");

        Assert.False(startInfo.RedirectStandardOutput);
        Assert.False(startInfo.RedirectStandardError);
        Assert.Null(startInfo.StandardOutputEncoding);
        Assert.Null(startInfo.StandardErrorEncoding);
        Assert.Equal("/usr/bin/open", startInfo.FileName);
        Assert.Equal("/tmp", startInfo.WorkingDirectory);
    }

    /// <summary>
    ///     Verifies that a redirected launch keeps the UTF-8 encodings used for emulator output.
    /// </summary>
    [Fact]
    public void Create_WithOutputRedirection_SetsUtf8Encodings()
    {
        var startInfo = HostProcess.Create("/usr/bin/open", "", "/tmp", redirectOutput: true);

        Assert.True(startInfo.RedirectStandardOutput);
        Assert.True(startInfo.RedirectStandardError);
        Assert.Equal(Encoding.UTF8, startInfo.StandardOutputEncoding);
        Assert.Equal(Encoding.UTF8, startInfo.StandardErrorEncoding);
    }
}
