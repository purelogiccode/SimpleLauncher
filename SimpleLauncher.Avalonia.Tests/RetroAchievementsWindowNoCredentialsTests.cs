using System.Net;
using Avalonia.Controls;
using Microsoft.Extensions.Configuration;
using SimpleLauncher.Avalonia.Services;
using SimpleLauncher.Avalonia.Services.RetroAchievements;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services.RetroAchievements;
using IResourceProvider = SimpleLauncher.Core.Interfaces.IResourceProvider;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression test for the RetroAchievements window with no credentials configured
///     (WPF parity): the initial profile load is triggered from Loaded, and the
///     credentials-missing path completes synchronously, so the inline NoProfile panel
///     must become visible and the loading overlay must be hidden instead of staying
///     stuck on "Loading...".
/// </summary>
public class RetroAchievementsWindowNoCredentialsTests
{
    [Fact]
    public async Task WithoutCredentials_ShowsNoProfilePanelAndHidesLoadingOverlay()
    {
        HeadlessAvalonia.EnsureInitialized();

        var resourceProvider = TestDependencies.ResourceProvider();
        var messageBox = TestDependencies.MessageBox();
        var logger = TestDependencies.Logger();
        var settings = TestDependencies.Settings(messageBox: messageBox);
        settings.RaUsername = "";
        settings.RaApiKey = "";

        var windowServiceProvider = new FakeWindowServiceProvider(resourceProvider.Object, messageBox.Object);

        var raService = new RetroAchievementsService(
            TestDependencies.HttpFactory(
                TestDependencies.HttpClientWith(_ => new HttpResponseMessage(HttpStatusCode.OK))).Object,
            new RetroAchievementsManager(),
            new ConfigurationBuilder().Build(),
            logger.Object);

        RetroAchievementsWindow? window = null;
        Border? loadingOverlay = null;
        Grid? noProfileOverlay = null;
        TextBlock? mainMessage = null;
        TextBlock? subMessage = null;

        HeadlessAvalonia.RunOnUiThread(() =>
        {
            window = new RetroAchievementsWindow(
                TestDependencies.PlaySound(settings), logger.Object, settings, raService,
                messageBox.Object, resourceProvider.Object, new LocalizationService(), windowServiceProvider);
            loadingOverlay = window.FindControl<Border>("LoadingOverlay");
            noProfileOverlay = window.FindControl<Grid>("NoProfileOverlay");
            mainMessage = window.FindControl<TextBlock>("NoProfileMainMessage");
            subMessage = window.FindControl<TextBlock>("NoProfileSubMessage");
            window.Show();
        });

        try
        {
            Assert.NotNull(window);
            Assert.NotNull(loadingOverlay);
            Assert.NotNull(noProfileOverlay);
            Assert.NotNull(mainMessage);
            Assert.NotNull(subMessage);

            await HeadlessAvalonia.WaitUntilAsync(() => HeadlessAvalonia.RunOnUiThread(() => window!.IsLoaded));
            await HeadlessAvalonia.WaitUntilAsync(() =>
                HeadlessAvalonia.RunOnUiThread(() => noProfileOverlay!.IsVisible && !loadingOverlay!.IsVisible));

            HeadlessAvalonia.RunOnUiThread(() =>
            {
                Assert.False(loadingOverlay!.IsVisible);
                Assert.True(noProfileOverlay!.IsVisible);
                Assert.Contains("not set", mainMessage!.Text ?? "", StringComparison.OrdinalIgnoreCase);
                Assert.Contains("configure your credentials", subMessage!.Text ?? "",
                    StringComparison.OrdinalIgnoreCase);
            });
        }
        finally
        {
            if (window is not null) HeadlessAvalonia.RunOnUiThread(() => window.Close());
        }
    }

    [Fact]
    public async Task ForAGameWindow_WithoutCredentials_HidesLoadingOverlayAndShowsNoAchievements()
    {
        HeadlessAvalonia.EnsureInitialized();

        var resourceProvider = TestDependencies.ResourceProvider();
        var messageBox = TestDependencies.MessageBox();
        var logger = TestDependencies.Logger();
        var settings = TestDependencies.Settings(messageBox: messageBox);
        settings.RaUsername = "";
        settings.RaApiKey = "";

        var windowServiceProvider = new FakeWindowServiceProvider(resourceProvider.Object, messageBox.Object);
        var raService = new RetroAchievementsService(
            TestDependencies.HttpFactory(
                TestDependencies.HttpClientWith(_ => new HttpResponseMessage(HttpStatusCode.OK))).Object,
            new RetroAchievementsManager(),
            new ConfigurationBuilder().Build(),
            logger.Object);

        RetroAchievementsForAGameWindow? window = null;
        Border? loadingOverlay = null;
        Grid? noAchievementsOverlay = null;

        HeadlessAvalonia.RunOnUiThread(() =>
        {
            window = new RetroAchievementsForAGameWindow(
                TestDependencies.PlaySound(settings), settings, raService, logger.Object,
                messageBox.Object, resourceProvider.Object, new LocalizationService(), windowServiceProvider);
            window.Initialize(1, "Test Game");
            loadingOverlay = window.FindControl<Border>("LoadingOverlay");
            noAchievementsOverlay = window.FindControl<Grid>("NoAchievementsOverlay");
            window.Show();
        });

        try
        {
            Assert.NotNull(window);
            Assert.NotNull(loadingOverlay);
            Assert.NotNull(noAchievementsOverlay);

            await HeadlessAvalonia.WaitUntilAsync(() => HeadlessAvalonia.RunOnUiThread(() => window!.IsLoaded));
            await HeadlessAvalonia.WaitUntilAsync(() =>
                HeadlessAvalonia.RunOnUiThread(() =>
                    noAchievementsOverlay!.IsVisible && !loadingOverlay!.IsVisible));

            HeadlessAvalonia.RunOnUiThread(() =>
            {
                Assert.False(loadingOverlay!.IsVisible);
                Assert.True(noAchievementsOverlay!.IsVisible);
            });
        }
        finally
        {
            if (window is not null) HeadlessAvalonia.RunOnUiThread(() => window.Close());
        }
    }

    [Fact]
    public async Task ClosingWindow_CancelsInFlightProfileRequest()
    {
        HeadlessAvalonia.EnsureInitialized();

        var resourceProvider = TestDependencies.ResourceProvider();
        var messageBox = TestDependencies.MessageBox();
        var logger = TestDependencies.Logger();
        var settings = TestDependencies.Settings(messageBox: messageBox);
        settings.RaUsername = "testuser";
        settings.RaApiKey = "testkey";

        var handler = new BlockingProfileHandler();
        var windowServiceProvider = new FakeWindowServiceProvider(resourceProvider.Object, messageBox.Object);
        var raService = new RetroAchievementsService(
            TestDependencies.HttpFactory(new HttpClient(handler)).Object,
            new RetroAchievementsManager(),
            new ConfigurationBuilder().Build(),
            logger.Object);

        RetroAchievementsWindow? window = null;
        HeadlessAvalonia.RunOnUiThread(() =>
        {
            window = new RetroAchievementsWindow(
                TestDependencies.PlaySound(settings), logger.Object, settings, raService,
                messageBox.Object, resourceProvider.Object, new LocalizationService(), windowServiceProvider);
            window.Show();
        });

        try
        {
            await handler.Started.WaitAsync(TimeSpan.FromSeconds(5));
            HeadlessAvalonia.RunOnUiThread(() => window!.Close());
            await handler.Cancelled.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            if (window is not null) HeadlessAvalonia.RunOnUiThread(() => window.Close());
        }
    }

    private sealed class BlockingProfileHandler : HttpMessageHandler
    {
        private readonly TaskCompletionSource<bool> _cancelled =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;
        public Task Cancelled => _cancelled.Task;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            _started.TrySetResult(true);
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                _cancelled.TrySetResult(true);
                throw;
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class FakeWindowServiceProvider(
        IResourceProvider resourceProvider,
        IUserDialogService messageBox) : IServiceProvider
    {
        private readonly IResourceProvider _resourceProvider = resourceProvider;
        private readonly IUserDialogService _messageBox = messageBox;

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IResourceProvider)) return _resourceProvider;
            if (serviceType == typeof(IUserDialogService)) return _messageBox;
            if (serviceType == typeof(LocalizationService)) return new LocalizationService();
            return null;
        }
    }
}