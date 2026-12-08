using Avalonia.Controls;
using Moq;
using SimpleLauncher.Avalonia.Services.AvaloniaServices;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Tests the Avalonia window-context wrapper: dispatcher exposure, owner resolution,
///     show/hide and the guarded no-window cases.
/// </summary>
public class AvaloniaWindowContextTests
{
    [Fact]
    public void Constructor_StoresTheDispatcher()
    {
        var dispatcher = new Mock<IDispatcherService>().Object;

        var context = new AvaloniaWindowContext(dispatcher);

        Assert.Same(dispatcher, context.Dispatcher);
        Assert.Null(context.OwnerWindow);
    }

    [Fact]
    public void PlatformWindow_WithoutAnyWindow_Throws()
    {
        var context = new AvaloniaWindowContext(new Mock<IDispatcherService>().Object);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            HeadlessAvalonia.RunOnUiThread(() => context.PlatformWindow));

        Assert.Contains("No window available", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Handle_WithoutAnyWindow_Throws()
    {
        var context = new AvaloniaWindowContext(new Mock<IDispatcherService>().Object);

        Assert.Throws<InvalidOperationException>(() =>
            HeadlessAvalonia.RunOnUiThread(() => context.Handle));
    }

    [Fact]
    public void ShowAndHide_UseTheOwnerWindow()
    {
        var context = new AvaloniaWindowContext(new Mock<IDispatcherService>().Object);
        var window = HeadlessAvalonia.RunOnUiThread(() =>
        {
            var owner = new Window();
            context.OwnerWindow = owner;
            return owner;
        });

        HeadlessAvalonia.RunOnUiThread(context.Show);
        Assert.True(HeadlessAvalonia.RunOnUiThread(() => window.IsVisible));

        HeadlessAvalonia.RunOnUiThread(context.Hide);
        Assert.False(HeadlessAvalonia.RunOnUiThread(() => window.IsVisible));

        HeadlessAvalonia.RunOnUiThread(() => window.Close());
    }

    [Fact]
    public void PlatformWindow_ReturnsTheOwnerWindow()
    {
        var context = new AvaloniaWindowContext(new Mock<IDispatcherService>().Object);
        var owner = HeadlessAvalonia.RunOnUiThread(() =>
        {
            var window = new Window();
            context.OwnerWindow = window;
            return window;
        });

        var platformWindow = HeadlessAvalonia.RunOnUiThread(() => context.PlatformWindow);

        Assert.Same(owner, platformWindow);
        HeadlessAvalonia.RunOnUiThread(() => owner.Close());
    }

    [Fact]
    public void Activate_OnAHeadlessWindow_DoesNotThrow()
    {
        var context = new AvaloniaWindowContext(new Mock<IDispatcherService>().Object);
        var window = HeadlessAvalonia.RunOnUiThread(() =>
        {
            var owner = new Window();
            owner.Show();
            context.OwnerWindow = owner;
            return owner;
        });

        HeadlessAvalonia.RunOnUiThread(context.Activate);

        HeadlessAvalonia.RunOnUiThread(() => window.Close());
    }
}
