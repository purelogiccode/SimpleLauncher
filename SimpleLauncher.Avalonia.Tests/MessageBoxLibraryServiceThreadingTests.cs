using Avalonia.Controls;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.AvaloniaServices;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression guards for message boxes raised from background work (bugs 70837/70892).
/// </summary>
public class MessageBoxLibraryServiceThreadingTests
{
    [Fact]
    public async Task ShowImageDownloadTimeout_FromWorkerThread_CreatesDialogOnUiThread()
    {
        HeadlessAvalonia.EnsureInitialized();

        var owner = HeadlessAvalonia.RunOnUiThread(() =>
        {
            var window = new Window();
            window.Show();
            return window;
        });

        Window? dialog = null;
        try
        {
            var service = new MessageBoxLibraryService(new StubWindowContext(owner),
                new ConfigurationBuilder().Build(), new LocalizationService());

            // Store scanners run on the thread pool; the timeout dialog must be marshaled
            // to the UI thread instead of constructing an Avalonia window on the worker.
            var dialogTask = Task.Run(() => service.ShowImageDownloadTimeoutMessageBoxAsync());

            dialog = await WaitForDialogAsync(owner, dialogTask);
            HeadlessAvalonia.RunOnUiThread(dialog.Close);

            await dialogTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            if (dialog is not null)
                HeadlessAvalonia.RunOnUiThread(() =>
                {
                    if (dialog.IsVisible) dialog.Close();
                });

            HeadlessAvalonia.RunOnUiThread(owner.Close);
        }
    }

    private static async Task<Window> WaitForDialogAsync(Window owner, Task dialogTask)
    {
        Window? dialog = null;
        await HeadlessAvalonia.WaitUntilAsync(() =>
        {
            if (dialogTask.IsFaulted) return true;
            dialog = HeadlessAvalonia.RunOnUiThread(() => owner.OwnedWindows.FirstOrDefault(window =>
                string.Equals(window.GetType().Name, "MessageDialogWindow", StringComparison.Ordinal) &&
                window.IsVisible));
            return dialog is not null;
        });

        // Surface the original exception instead of a timeout when the dialog never appears.
        if (dialogTask.IsFaulted) await dialogTask;

        return dialog ?? throw new InvalidOperationException("The message dialog was not created.");
    }

    private sealed class StubWindowContext(Window owner) : IWindowContext
    {
        public IntPtr Handle => IntPtr.Zero;

        public IDispatcherService Dispatcher { get; } = new AvaloniaDispatcherService();

        public object PlatformWindow => owner;

        public void Show()
        {
        }

        public void Hide()
        {
        }

        public void Activate()
        {
        }
    }
}
