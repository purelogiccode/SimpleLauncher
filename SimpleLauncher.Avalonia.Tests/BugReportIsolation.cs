using System.Runtime.CompilerServices;
using DiagnosticsSink = SimpleLauncher.Diagnostics.BugReportApiSink;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Marks the test process so the production bug-report sink never submits real reports
///     to the live API. Mirrors the WPF reference test project's isolation module initializer.
/// </summary>
internal static class BugReportIsolation
{
    [ModuleInitializer]
    internal static void DisableLiveBugReports()
    {
        Environment.SetEnvironmentVariable(DiagnosticsSink.DisableBugReportsEnvironmentVariable, "1");
    }
}

/// <summary>
///     Guards the test-process isolation switch.
/// </summary>
public class BugReportIsolationTests
{
    [Fact]
    public void TestProcessDisablesLiveBugReports()
    {
        Assert.Equal("1",
            Environment.GetEnvironmentVariable(DiagnosticsSink.DisableBugReportsEnvironmentVariable));
    }
}
