using System.ComponentModel;
using SimpleLauncher.Avalonia.Interfaces;
using SimpleLauncher.Avalonia.Services.UpdateStatusBar;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the status bar helper: no-op before initialization, UI-thread forwarding,
///     restart-on-update and the auto-clear timer.
/// </summary>
public class AvaloniaUpdateStatusBarServiceTests
{
    [Fact]
    public void UpdateBeforeInitialize_IsIgnored()
    {
        var service = new AvaloniaUpdateStatusBarService();

        service.UpdateContent("hello");
        service.Clear();

        // Nothing to assert beyond "does not throw": there is no host yet.
    }

    [Fact]
    public async Task UpdateContent_ForwardsTheTextToTheHost()
    {
        var host = new RecordingStatusBarHost();
        var service = new AvaloniaUpdateStatusBarService(timeoutSeconds: 60);
        service.Initialize(host);

        service.UpdateContent("Loading...");

        await HeadlessAvalonia.WaitUntilAsync(() => string.Equals(host.LastText, "Loading...", StringComparison.Ordinal));
        Assert.Contains("Loading...", host.History, StringComparer.Ordinal);
    }

    [Fact]
    public async Task UpdateContent_ReplacesThePreviousText()
    {
        var host = new RecordingStatusBarHost();
        var service = new AvaloniaUpdateStatusBarService(timeoutSeconds: 60);
        service.Initialize(host);

        service.UpdateContent("first");
        await HeadlessAvalonia.WaitUntilAsync(() => string.Equals(host.LastText, "first", StringComparison.Ordinal));
        service.UpdateContent("second");
        await HeadlessAvalonia.WaitUntilAsync(() => string.Equals(host.LastText, "second", StringComparison.Ordinal));

        Assert.Equal("second", host.LastText);
    }

    [Fact]
    public async Task Clear_EmptiesTheStatusTextImmediately()
    {
        var host = new RecordingStatusBarHost();
        var service = new AvaloniaUpdateStatusBarService(timeoutSeconds: 60);
        service.Initialize(host);

        service.UpdateContent("temporary");
        await HeadlessAvalonia.WaitUntilAsync(() => string.Equals(host.LastText, "temporary", StringComparison.Ordinal));
        service.Clear();
        await HeadlessAvalonia.WaitUntilAsync(() => string.Equals(host.LastText, "", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AutoClearTimer_EmptiesTheStatusTextAfterTheTimeout()
    {
        var host = new RecordingStatusBarHost();
        var service = new AvaloniaUpdateStatusBarService(timeoutSeconds: 1);
        service.Initialize(host);

        service.UpdateContent("transient");

        await HeadlessAvalonia.WaitUntilAsync(() => string.Equals(host.LastText, "transient", StringComparison.Ordinal));
        await HeadlessAvalonia.WaitUntilAsync(() => string.Equals(host.LastText, "", StringComparison.Ordinal), timeoutMs: 10000);
    }

    [Fact]
    public void Service_DoesNotImplementINotifyPropertyChanged()
    {
        // Sanity guard: the service is a UI helper, not a bindable view model.
        Assert.False(new AvaloniaUpdateStatusBarService() is INotifyPropertyChanged);
    }

    private sealed class RecordingStatusBarHost : IAvaloniaStatusBarHost
    {
        private readonly Lock _sync = new();
        private readonly List<string> _history = [];
        private string _lastText = "";

        public string LastText
        {
            get
            {
                lock (_sync) return _lastText;
            }
        }

        public IReadOnlyList<string> History
        {
            get
            {
                lock (_sync) return _history.ToList();
            }
        }

        public void SetStatusText(string text)
        {
            lock (_sync)
            {
                _lastText = text;
                _history.Add(text);
            }
        }
    }
}
