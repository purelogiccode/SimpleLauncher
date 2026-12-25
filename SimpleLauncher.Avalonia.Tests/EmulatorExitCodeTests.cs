using Microsoft.Extensions.Configuration;
using Moq;
using Serilog.Core;
using Serilog.Events;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.GameLauncher;
using SimpleLauncher.Avalonia.Services.SystemManager;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression tests for the post-exit error analysis: an emulator the app launched
///     successfully but which then died is an emulator-side/environment outcome, not an app
///     bug, so it must be logged at Information level (never Warning+, which reaches the
///     bug-report sink). Bugs 67748/67749 filed reports for a RetroArch AppImage that died
///     with exit code 135 before producing any output. The user-facing dialogs are unchanged.
///     The tests inject a recording logger into <see cref="EmulatorExitAnalyzer" /> instead of mutating global state.
/// </summary>
public class EmulatorExitCodeTests
{
    /// <summary>
    ///     Verifies that an unclassified RetroArch exit (AppImage dying with code 135 and no
    ///     output, bugs 67748/67749) is logged at Information, never Warning/Error.
    /// </summary>
    [Fact]
    public async Task RetroArchUnclassifiedExit135LogsInformationNeverWarningOrError()
    {
        var sink = new ListSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var messageBox = new Mock<IUserDialogService>();
        var analyzer = CreateAnalyzer(messageBox.Object, logger);
        var emulator = new Emulator
        {
            EmulatorName = "RetroArch",
            EmulatorLocation = "/home/vm/SimpleLauncher/emulators/RetroArch/RetroArch-Linux-x86_64.AppImage",
            ReceiveANotificationOnEmulatorError = false
        };

        await InvokeAnalyzeProcessExitAsync(analyzer, 135, "",
            "Setting $HOME to /home/vm/SimpleLauncher/emulators/RetroArch/RetroArch-Linux-x86_64.AppImage.home",
            "/home/vm/SimpleLauncher/emulators/RetroArch/RetroArch-Linux-x86_64.AppImage",
            "-L cores/snes9x_libretro.so -f game.zip", "RetroArch",
            "/home/vm/SimpleLauncher/emulators/RetroArch", emulator);

        var relevant = sink.EventsMatching("RetroArch parameter issue.");
        Assert.Single(relevant);
        Assert.Equal(LogEventLevel.Information, relevant[0].Level);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("RetroArchParameterIssue", StringComparison.Ordinal))), Times.Never);
    }

    /// <summary>
    ///     Verifies that the generic fallback for any other unclassified non-zero exit also
    ///     logs at Information, never Warning/Error.
    /// </summary>
    [Fact]
    public async Task GenericUnclassifiedExitLogsInformationNeverWarningOrError()
    {
        var sink = new ListSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var messageBox = new Mock<IUserDialogService>();
        var analyzer = CreateAnalyzer(messageBox.Object, logger);
        var emulator = new Emulator
        {
            EmulatorName = "Dolphin",
            EmulatorLocation = "/home/vm/SimpleLauncher/emulators/Dolphin/dolphin",
            ReceiveANotificationOnEmulatorError = false
        };

        await InvokeAnalyzeProcessExitAsync(analyzer, 135, "some output", "",
            "/home/vm/SimpleLauncher/emulators/Dolphin/dolphin", "game.iso", "Dolphin",
            "/home/vm/SimpleLauncher/emulators/Dolphin", emulator);

        var relevant = sink.EventsMatching("Emulator exited with error.");
        Assert.Single(relevant);
        Assert.Equal(LogEventLevel.Information, relevant[0].Level);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("SimpleLaunchercouldnotlaunch\n\n", StringComparison.Ordinal))), Times.Never);
    }

    /// <summary>
    ///     Verifies that exit code 1113 (ERROR_NO_UNICODE_TRANSLATION - the emulator
    ///     could not convert a Unicode ROM path to its ANSI code page, bug 67583) is
    ///     classified as an expected path/environment condition: its dedicated branch
    ///     logs at Information, never Warning/Error.
    /// </summary>
    [Fact]
    public async Task UnicodePathConversionExit1113LogsInformationNeverWarningOrError()
    {
        var sink = new ListSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var messageBox = new Mock<IUserDialogService>();
        var analyzer = CreateAnalyzer(messageBox.Object, logger);
        var emulator = new Emulator
        {
            EmulatorName = "Ymir",
            EmulatorLocation = @"D:\Emulators\Saturn\ymir-sdl3.exe",
            ReceiveANotificationOnEmulatorError = false
        };

        await InvokeAnalyzeProcessExitAsync(analyzer, 1113, "",
            "System error: No mapping for the Unicode character exists in the target multi-byte code page.",
            @"D:\Emulators\Saturn\ymir-sdl3.exe",
            "\"D:\\ROMS\\D???\\D???Disc1.cue\"", "Ymir", @"D:\Emulators\Saturn", emulator);

        var relevant = sink.EventsMatching("Emulator Unicode/ANSI path conversion error.");
        Assert.Single(relevant);
        Assert.Equal(LogEventLevel.Information, relevant[0].Level);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("SimpleLaunchercouldnotlaunch\n\n", StringComparison.Ordinal))), Times.Never);
    }

    /// <summary>
    ///     RetroArch reporting mkdir permission denied (special characters in the path) is
    ///     an expected user-environment condition: it must be logged at Information, never
    ///     Warning/Error, so it does not reach the bug-report sink.
    /// </summary>
    [Fact]
    public async Task RetroArchSpecialCharactersPermissionDenied_LogsInformationNeverWarningOrError()
    {
        var sink = new ListSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var messageBox = new Mock<IUserDialogService>();
        var analyzer = CreateAnalyzer(messageBox.Object, logger);
        var emulator = new Emulator
        {
            EmulatorName = "RetroArch",
            EmulatorLocation = "/home/vm/SimpleLauncher/emulators/RetroArch/retroarch",
            ReceiveANotificationOnEmulatorError = false
        };

        await InvokeAnalyzeProcessExitAsync(analyzer, 1, "",
            "mkdir( \"/home/user/My:Bad:Path\" ): Permission denied",
            "/home/vm/SimpleLauncher/emulators/RetroArch/retroarch", "-L core.so game.zip",
            "RetroArch", "/home/vm/SimpleLauncher/emulators/RetroArch", emulator);

        var relevant = sink.EventsMatching("RetroArch special characters error.");
        Assert.Single(relevant);
        Assert.Equal(LogEventLevel.Information, relevant[0].Level);
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
    }

    /// <summary>
    ///     Bugs 71336/71337: an emulator that dies on startup with STATUS_DLL_NOT_FOUND
    ///     (-1073741515) is a missing-system-library environment condition, not an app bug;
    ///     it must be logged at Information only and never reach the bug-report sink.
    /// </summary>
    [Fact]
    public async Task MissingSystemDllExitCodeLogsInformationNeverWarningOrError()
    {
        var sink = new ListSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var messageBox = new Mock<IUserDialogService>();
        var analyzer = CreateAnalyzer(messageBox.Object, logger);
        var emulator = new Emulator
        {
            EmulatorName = "Yuzu",
            EmulatorLocation = @"C:\Emulators\Switch\yuzu.exe",
            ReceiveANotificationOnEmulatorError = false
        };

        await InvokeAnalyzeProcessExitAsync(analyzer, -1073741515, "", "",
            @"C:\Emulators\Switch\yuzu.exe", "\"C:\\Games\\Mario Kart 8 Deluxe.nsp\"",
            "Yuzu", @"C:\Emulators\Switch", emulator);

        var relevant = sink.EventsMatching("Emulator missing system DLL error.");
        Assert.Single(relevant);
        Assert.Equal(LogEventLevel.Information, relevant[0].Level);
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
    }

    /// <summary>
    ///     Bugs 71341/71342: MAME reporting missing ROM-set files ("NOT FOUND" /
    ///     "Required files are missing") is a user-content condition, logged at Information
    ///     with the MAME ROM-set guidance instead of filing a bug report.
    /// </summary>
    [Fact]
    public async Task MameMissingRomSetLogsInformationNeverWarningOrError()
    {
        var sink = new ListSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var messageBox = new Mock<IUserDialogService>();
        var analyzer = CreateAnalyzer(messageBox.Object, logger);
        var emulator = new Emulator
        {
            EmulatorName = "MAME",
            EmulatorLocation = @"C:\Emulators\NeoGeo\mame.bat",
            ReceiveANotificationOnEmulatorError = false
        };
        const string output =
            "257-p1.p1 NOT FOUND (tried in kof2000 neogeo)\n" +
            "Fatal error: Required files are missing, the machine cannot be run.";

        await InvokeAnalyzeProcessExitAsync(analyzer, 2, "", output,
            @"C:\Emulators\NeoGeo\mame.bat", "\"C:\\Games\\NeoGeo\\kof2000.7z\"",
            "MAME", @"C:\Emulators\NeoGeo", emulator);

        var relevant = sink.EventsMatching("MAME ROM set error.");
        Assert.Single(relevant);
        Assert.Equal(LogEventLevel.Information, relevant[0].Level);
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
    }

    /// <summary>
    ///     Bugs 71343/71345: Xenia exiting with code 1 after its own startup dump is an
    ///     emulator/content outcome; the generic post-exit fallback must log at Information
    ///     and stay out of the bug-report sink.
    /// </summary>
    [Fact]
    public async Task XeniaNonZeroExitLogsInformationNeverWarningOrError()
    {
        var sink = new ListSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var messageBox = new Mock<IUserDialogService>();
        var analyzer = CreateAnalyzer(messageBox.Object, logger);
        var emulator = new Emulator
        {
            EmulatorName = "Xenia",
            EmulatorLocation = @"C:\Emulators\Xbox360\xenia_canary.exe",
            ReceiveANotificationOnEmulatorError = false
        };

        await InvokeAnalyzeProcessExitAsync(analyzer, 1, "i> Build: canary_experimental", "",
            @"C:\Emulators\Xbox360\xenia_canary.exe", "\"C:\\Games\\Gears of War 3.zar\"",
            "Xenia", @"C:\Emulators\Xbox360", emulator);

        var relevant = sink.EventsMatching("Emulator exited with error.");
        Assert.Single(relevant);
        Assert.Equal(LogEventLevel.Information, relevant[0].Level);
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
    }

    /// <summary>
    ///     Bugs 71376/71378: Ryujinx dying with a .NET unhandled exception
    ///     (-532462766 / 0xE0434352) is an emulator-side crash, not an app defect; the
    ///     generic post-exit fallback logs it at Information only.
    /// </summary>
    [Fact]
    public async Task RyujinxUnhandledExceptionExitLogsInformationNeverWarningOrError()
    {
        var sink = new ListSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var messageBox = new Mock<IUserDialogService>();
        var analyzer = CreateAnalyzer(messageBox.Object, logger);
        var emulator = new Emulator
        {
            EmulatorName = "Ryujinx",
            EmulatorLocation = @"C:\Emulators\Switch\Ryujinx.exe",
            ReceiveANotificationOnEmulatorError = false
        };
        const string output =
            "Unhandled exception. Ryujinx.Memory.InvalidMemoryRegionException: " +
            "Attempted to access an invalid memory region.";

        await InvokeAnalyzeProcessExitAsync(analyzer, -532462766, "", output,
            @"C:\Emulators\Switch\Ryujinx.exe", "\"C:\\Games\\Puyo Puyo Tetris 2.nsp\"",
            "Ryujinx", @"C:\Emulators\Switch", emulator);

        var relevant = sink.EventsMatching("Emulator exited with error.");
        Assert.Single(relevant);
        Assert.Equal(LogEventLevel.Information, relevant[0].Level);
        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
    }

    /// <summary>
    ///     Bugs 67522/67529: MAME echoing a full ROM path as the system name logs the
    ///     dedicated parameter hint and the unknown-system error, both at Information -
    ///     never Warning/Error (notifications disabled: dialogs are covered by the WPF
    ///     suite, this pins the log classification).
    /// </summary>
    [Fact]
    public async Task MameUnknownSystemWithFullPath_LogsParameterHintAtInformation()
    {
        var sink = new ListSink();
        var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        var messageBox = new Mock<IUserDialogService>();
        var analyzer = CreateAnalyzer(messageBox.Object, logger);
        var emulator = new Emulator
        {
            EmulatorName = "MAME",
            EmulatorLocation = @"D:\MAME\mame.exe",
            ReceiveANotificationOnEmulatorError = false
        };

        var mameError =
            "Unknown system 'J:\\ROMS [Mame]\\MAME 0.289 ROMs (merged)\\a1cass.zip'\n" +
            "\"J:\\ROMS [Mame]\\MAME 0.289 ROMs (merged)\\a1cass.zip\" approximately matches the following\n" +
            "supported machines (best match first):\n" +
            "roma2             Mephisto Roma II";

        await InvokeAnalyzeProcessExitAsync(analyzer, 5, "", mameError,
            @"D:\MAME\mame.exe", "-rompath \"J:\\roms\" \"J:\\roms\\a1cass.zip\"",
            "MAME", @"D:\MAME", emulator);

        var hints = sink.EventsMatching("[MAME Parameter Hint]");
        Assert.Single(hints);
        Assert.Equal(LogEventLevel.Information, hints[0].Level);

        var unknownSystem = sink.EventsMatching("MAME Unknown system error.");
        Assert.Single(unknownSystem);
        Assert.Equal(LogEventLevel.Information, unknownSystem[0].Level);

        Assert.DoesNotContain(sink.Events, static e => e.Level >= LogEventLevel.Warning);
        messageBox.Verify(m => m.ShowDialogAsync(It.Is<UserDialogRequest>(r => r.ResolveMessage(k => k).Contains("SimpleLaunchercouldnotlaunch\n\n", StringComparison.Ordinal))), Times.Never);
    }

    /// <summary>
    ///     The full-path diagnosis detects MAME's echoed directory-separated argument
    ///     and produces the bare-machine-name guidance (bugs 67522/67529).
    /// </summary>
    [Fact]
    public void DiagnoseMameFullPathArgument_FullPath_ReturnsHint()
    {
        var output =
            "Unknown system 'J:\\ROMS [Mame]\\a1cass.zip'\n" +
            "\"J:\\ROMS [Mame]\\a1cass.zip\" approximately matches the following";

        var result = EmulatorExitAnalyzer.DiagnoseMameFullPathArgument(output);

        Assert.NotNull(result);
        Assert.Contains("bare machine name", result, StringComparison.Ordinal);
        Assert.Contains("J:\\ROMS [Mame]\\a1cass.zip", result, StringComparison.Ordinal);
    }

    /// <summary>
    ///     A bare machine name that MAME simply does not know (wrong ROM-set name)
    ///     gets no path hint - that is a ROM-set problem, not a parameter problem.
    /// </summary>
    [Fact]
    public void DiagnoseMameFullPathArgument_BareName_ReturnsNull()
    {
        Assert.Null(EmulatorExitAnalyzer.DiagnoseMameFullPathArgument("Unknown system 'a1cass' approximately matches"));
    }

    private static EmulatorExitAnalyzer CreateAnalyzer(IUserDialogService messageBox, ILogger logger)
    {
        var configuration = new ConfigurationBuilder().Build();
        var askAi = new AskAiToFixParameters(
            messageBox,
            new Mock<IParameterResolverService>().Object,
            new Mock<ISystemConfigurationWriterService>().Object,
            new SystemManagerService(configuration),
            logger,
            new LocalizationService());
        return new EmulatorExitAnalyzer(configuration, logger, messageBox, askAi,
            new Mock<IExternalLinkService>().Object);
    }

    private static Task InvokeAnalyzeProcessExitAsync(EmulatorExitAnalyzer analyzer, int exitCode, string stdout,
        string stderr, string emulatorPath, string arguments, string emulatorName, string? emulatorLocation,
        Emulator emulator)
    {
        return analyzer.AnalyzeProcessExitAsync(
            exitCode, stdout, stderr, emulatorPath, arguments, emulatorName, emulatorLocation, emulator,
            Mock.Of<ISystemManager>(), null);
    }
    private sealed class ListSink : ILogEventSink
    {
        private readonly Lock _sync = new();
        private readonly List<LogEvent> _events = new();

        public void Emit(LogEvent logEvent)
        {
            lock (_sync)
            {
                _events.Add(logEvent);
            }
        }

        public IReadOnlyList<LogEvent> Events
        {
            get
            {
                lock (_sync)
                {
                    return _events.ToList();
                }
            }
        }

        public IReadOnlyList<LogEvent> EventsMatching(string text)
        {
            lock (_sync)
            {
                return _events.Where(e => e.RenderMessage().Contains(text, StringComparison.Ordinal)).ToList();
            }
        }
    }
}
