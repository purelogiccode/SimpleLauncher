using SimpleLauncher.Core.Services.UnifiedSettings;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression tests for the async-local database test seams: parallel test flows must not
///     redirect each other's database path or native-library availability override.
/// </summary>
public class DatabaseOverrideIsolationTests
{
    [Fact]
    public async Task DatabasePathOverrideIsIsolatedBetweenConcurrentAsyncFlows()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "sl-override-isolation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var pathA = Path.Combine(tempRoot, "a", "settings.dat");
        var pathB = Path.Combine(tempRoot, "b", "settings.dat");

        try
        {
            Assert.Null(UnifiedSettingsDatabase.DatabasePathOverride);

            var bothSet = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var setCount = 0;

            async Task<string> RunFlow(string path)
            {
                UnifiedSettingsDatabase.DatabasePathOverride = path;
                try
                {
                    if (Interlocked.Increment(ref setCount) == 2) bothSet.TrySetResult();
                    await bothSet.Task;

                    // Yield so the other flow continues interleaved on its own context.
                    await Task.Yield();
                    Assert.Equal(path, UnifiedSettingsDatabase.DatabasePathOverride);
                    return UnifiedSettingsDatabase.GetDatabasePath();
                }
                finally
                {
                    UnifiedSettingsDatabase.DatabasePathOverride = null;
                }
            }

            var results = await Task.WhenAll(RunFlow(pathA), RunFlow(pathB));

            Assert.Equal([pathA, pathB], results);
            Assert.Null(UnifiedSettingsDatabase.DatabasePathOverride);
        }
        finally
        {
            UnifiedSettingsDatabase.DatabasePathOverride = null;
            try
            {
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
            catch
            {
                // Temp cleanup best-effort.
            }
        }
    }

    [Fact]
    public async Task NativeLibraryOverrideIsIsolatedBetweenConcurrentAsyncFlows()
    {
        Assert.Null(UnifiedSettingsDatabase.NativeLibraryAvailabilityOverride);

        var bothSet = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var setCount = 0;

        async Task<bool?> RunFlow(bool? value)
        {
            UnifiedSettingsDatabase.NativeLibraryAvailabilityOverride = value;
            try
            {
                if (Interlocked.Increment(ref setCount) == 2) bothSet.TrySetResult();
                await bothSet.Task;
                await Task.Yield();
                return UnifiedSettingsDatabase.NativeLibraryAvailabilityOverride;
            }
            finally
            {
                UnifiedSettingsDatabase.NativeLibraryAvailabilityOverride = null;
            }
        }

        var results = await Task.WhenAll(RunFlow(false), RunFlow(null));

        Assert.Equal([false, null], results);
        Assert.Null(UnifiedSettingsDatabase.NativeLibraryAvailabilityOverride);
    }
}
