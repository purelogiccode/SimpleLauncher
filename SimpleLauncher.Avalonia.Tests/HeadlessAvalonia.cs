using System.Diagnostics;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Shared test infrastructure: initializes the Avalonia headless platform on a
///     dedicated UI thread (whose dispatcher pump runs for the whole test session),
///     so Bitmap / TrayIcon / Dispatcher-dependent code can be tested without a display.
/// </summary>
internal static class HeadlessAvalonia
{
    private static readonly Lock Sync = new();
    private static readonly CancellationTokenSource Lifetime = new();
    private static readonly TaskCompletionSource<bool> Initialization =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static bool _started;

    /// <summary>
    ///     Starts the headless UI thread as soon as the test assembly is loaded, before any
    ///     test can touch <see cref="Dispatcher.UIThread" /> on its own thread. The platform
    ///     setup runs on the pump thread; this initializer only starts the thread so it does
    ///     not block assembly loading (blocking here deadlocks the Avalonia setup).
    /// </summary>
    [ModuleInitializer]
    internal static void StartForTestSession()
    {
        StartInitialization();
    }

    /// <summary>
    ///     Initializes the headless Avalonia platform once per test session. The platform
    ///     is set up on a dedicated background "UI thread" that continuously pumps the
    ///     dispatcher, so worker threads can safely post to Dispatcher.UIThread.
    /// </summary>
    public static void EnsureInitialized()
    {
        StartInitialization();
        if (!Initialization.Task.Wait(TimeSpan.FromSeconds(60)))
            throw new TimeoutException("The Avalonia headless platform failed to initialize within 60 seconds.");
    }

    private static void StartInitialization()
    {
        lock (Sync)
        {
            if (_started) return;
            _started = true;
        }

        var uiThread = new Thread(() =>
            {
                try
                {
                    AppBuilder.Configure<Application>()
                        .UseHeadless(new AvaloniaHeadlessPlatformOptions())
                        .SetupWithoutStarting();

                    // Force the UI dispatcher to be created on this thread BEFORE the
                    // ready signal, so Dispatcher.UIThread is owned by the pump below.
                    _ = Dispatcher.UIThread;
                    Initialization.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    // Surface the failure to waiting tests instead of crashing the host
                    // with an unhandled exception on a background thread.
                    Initialization.TrySetException(ex);
                    return;
                }

                while (!Lifetime.IsCancellationRequested)
                {
                    Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(1);
                }
            })
            { IsBackground = true, Name = "AvaloniaTestUiThread" };
        uiThread.Start();
    }

    /// <summary>
    ///     Runs a function on the UI thread and returns its result.
    /// </summary>
    public static T RunOnUiThread<T>(Func<T> action)
    {
        EnsureInitialized();
        return Dispatcher.UIThread.InvokeAsync(action).GetTask().GetAwaiter().GetResult();
    }

    /// <summary>
    ///     Runs an action on the UI thread.
    /// </summary>
    public static void RunOnUiThread(Action action)
    {
        EnsureInitialized();
        Dispatcher.UIThread.InvokeAsync(action).GetTask().GetAwaiter().GetResult();
    }

    /// <summary>
    ///     Polls until the given condition becomes true (UI work is pumped by the
    ///     dedicated UI thread in the background), failing after the timeout.
    /// </summary>
    public static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 10000)
    {
        EnsureInitialized();
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.ElapsedMilliseconds > timeoutMs) throw new TimeoutException("Condition not met within the timeout.");

            await Task.Delay(5);
        }
    }
}
