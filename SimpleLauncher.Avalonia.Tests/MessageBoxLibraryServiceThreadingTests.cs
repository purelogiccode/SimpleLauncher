using Avalonia.Controls;
using Avalonia.Interactivity;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.AvaloniaServices;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression guards for message boxes raised from background work (bugs 70837/70892).
///     Dialog tests share the headless UI thread's focus/owner state, so keep them out of
///     parallel execution with other window tests.
/// </summary>
[Collection(nameof(MutatesStaticAppState))]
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
            var dialogTask = Task.Run(() => service.ShowAsync(UserDialogRequest.Warning("SimpleLauncherCouldNotDownloadImages", "ImageDownloadError", additionalMessageKeys: new[] { "ThisMayBeDueToCountryFirewallRestrictions", "PleaseTryAgainBehindAVpn" })));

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

    [Fact]
    public async Task ShowAsync_WithKeyedRequest_ResolvesLocalizedMessageAndTitle()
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

            var dialogTask = service.ShowAsync(
                UserDialogRequest.Info("Thereisnocoverfileassociated", "Covernotfound"));

            dialog = await WaitForDialogAsync(owner, dialogTask);
            var (title, message) = HeadlessAvalonia.RunOnUiThread(() =>
                (dialog.Title, dialog.FindControl<TextBlock>("MessageText")?.Text));

            Assert.Equal("Cover not found", title);
            Assert.Equal("There is no cover file associated with this game.", message);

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

    [Fact]
    public async Task ShowDialogAsync_WithKeyedQuestion_ReturnsSelectedButton()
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

            var dialogTask = service.ShowDialogAsync(
                UserDialogRequest.Question("Pleaseenterasearchterm", "Warning"));

            dialog = await WaitForDialogAsync(owner, dialogTask);
            HeadlessAvalonia.RunOnUiThread(() =>
            {
                var yesButton = dialog.FindControl<StackPanel>("ButtonsPanel")!.Children
                    .OfType<Button>()
                    .Single(button => Equals(button.Content, "Yes"));
                yesButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });

            var result = await dialogTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(MessageBoxResult.Yes, result);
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
