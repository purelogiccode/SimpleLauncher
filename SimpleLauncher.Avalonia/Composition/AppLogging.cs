using Microsoft.Extensions.Configuration;
using Serilog.Events;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Diagnostics;
using BugReportApiSink = SimpleLauncher.Core.Services.DebugAndBugReport.BugReportApiSink;
using PathHelper = SimpleLauncher.Core.Services.CheckPaths.PathHelper;

namespace SimpleLauncher.Avalonia.Composition;

/// <summary>
///     Configures the application's Serilog pipeline and bug-report sink.
/// </summary>
internal static class AppLogging
{
    /// <summary>
    ///     Creates the log folder, configures Serilog, and returns the bug-report sink wired to it.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The bug-report sink and the log folder path.</returns>
    internal static (BugReportApiSink Sink, string LogFolder) Configure(IConfiguration configuration)
    {
        var appDataLogFolder = AppDataPaths.SimpleLauncherDataFolder;
        Directory.CreateDirectory(appDataLogFolder);

        // Sink that forwards Warning+ events to the bug report API
        var bugReportSink = new BugReportApiSink();

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .Enrich.FromLogContext()
            .WriteTo.Debug(outputTemplate: "[{Level}] {Timestamp:HH:mm:ss.fff} - {Message}{NewLine}{Exception}")
            .WriteTo.Async(a => a.File(
                PathHelper.ResolveLogFilePath(configuration),
                LogEventLevel.Warning,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level}] {Message}{NewLine}{Exception}",
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7))
            .WriteTo.Sink(new DebugWindowSink())
            .WriteTo.Sink(bugReportSink)
            .CreateLogger();
        Log.Information("SimpleLauncher.Avalonia starting up");

        return (bugReportSink, appDataLogFolder);
    }
}
