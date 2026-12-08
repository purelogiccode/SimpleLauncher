using System.Diagnostics;
using System.Text;
using SimpleLauncher.Core.Services;

namespace SimpleLauncher.Avalonia.Services.GameLauncher;

/// <summary>
///     Creates <see cref="ProcessStartInfo" /> instances for programs that live outside an
///     application sandbox. Emulators are installed by the user on the host; a Flatpak build
///     must launch them through <c>flatpak-spawn --host</c> so they see the host libraries,
///     devices and display instead of the isolated runtime.
/// </summary>
internal static class HostProcess
{
    /// <summary>
    ///     Builds the start info for an emulator/tool launch, routing through the host when
    ///     the application runs inside a Flatpak sandbox. Outside Flatpak this is exactly the
    ///     direct launch the app has always used.
    /// </summary>
    public static ProcessStartInfo Create(
        string fileName,
        string arguments,
        string workingDirectory,
        bool useShellExecute = false,
        bool redirectOutput = false)
    {
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = useShellExecute,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = redirectOutput,
            RedirectStandardError = redirectOutput
        };

        // .NET only accepts the encoding properties when the matching stream is
        // redirected; Process.Start throws InvalidOperationException otherwise. Setting
        // them unconditionally broke every non-redirected launch (BUG-70992: macOS
        // .url shortcuts, Linux shell shortcuts).
        if (redirectOutput)
        {
            startInfo.StandardOutputEncoding = Encoding.UTF8;
            startInfo.StandardErrorEncoding = Encoding.UTF8;
        }

        if (!PackagingEnvironment.IsFlatpak || useShellExecute)
        {
            startInfo.FileName = fileName;
            startInfo.Arguments = arguments;
            return startInfo;
        }

        startInfo.FileName = "flatpak-spawn";

        startInfo.ArgumentList.Add("--host");
        if (!string.IsNullOrWhiteSpace(workingDirectory))
            startInfo.ArgumentList.Add($"--directory={workingDirectory}");

        // Pass the emulator and its arguments as real argv entries. Routing through a shell
        // would expand $/backticks embedded in ROM paths (and make quotes in filenames an
        // injection vector); flatpak-spawn forwards argv unchanged to the host process.
        startInfo.ArgumentList.Add("--");
        startInfo.ArgumentList.Add(fileName);
        foreach (var argument in CommandLineSplitter.Split(arguments))
            startInfo.ArgumentList.Add(argument);

        return startInfo;
    }
}
