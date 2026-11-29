using Avalonia.Controls;
using SimpleLauncher.Avalonia.Services;

namespace SimpleLauncher.Avalonia.Tests;

/// <summary>
///     Regression tests for <see cref="DialogWindowHelper" />: Avalonia refuses to show a modal
///     dialog when its owner is not visible, which crashed the first-run flow when the main
///     window had been minimized to the tray (bug 70742).
/// </summary>
public class DialogWindowHelperTests
{
    [Fact]
    public async Task ShowDialogAsync_HiddenOwner_ShowsStandaloneWindow()
    {
        HeadlessAvalonia.EnsureInitialized();

        Window? owner = null;
        Window? dialog = null;
        Task<bool>? showTask = null;

        HeadlessAvalonia.RunOnUiThread(() =>
        {
            // Same state as a window minimized to the tray: shown once, then hidden.
            owner = new Window();
            owner.Show();
            owner.Hide();
            dialog = new Window();
            showTask = DialogWindowHelper.ShowDialogAsync(owner, dialog);
        });

        try
        {
            await HeadlessAvalonia.WaitUntilAsync(() => IsVisibleOnUiThread(dialog!));

            // A modal dialog has an owner (IsDialog true); the fallback is a standalone window.
            Assert.False(HeadlessAvalonia.RunOnUiThread(() => dialog!.IsDialog));

            HeadlessAvalonia.RunOnUiThread(dialog!.Close);

            Assert.True(await showTask!);
        }
        finally
        {
            HeadlessAvalonia.RunOnUiThread(owner!.Close);
        }
    }

    [Fact]
    public async Task ShowDialogAsync_VisibleOwner_KeepsModalBehavior()
    {
        HeadlessAvalonia.EnsureInitialized();

        Window? owner = null;
        Window? dialog = null;
        Task<bool>? showTask = null;

        HeadlessAvalonia.RunOnUiThread(() =>
        {
            owner = new Window();
            owner.Show();
            dialog = new Window();
            showTask = DialogWindowHelper.ShowDialogAsync(owner, dialog);
        });

        try
        {
            await HeadlessAvalonia.WaitUntilAsync(() => IsVisibleOnUiThread(dialog!));

            HeadlessAvalonia.RunOnUiThread(() =>
            {
                Assert.True(dialog!.IsDialog);
                Assert.Same(owner, dialog.Owner);
            });

            HeadlessAvalonia.RunOnUiThread(dialog!.Close);

            Assert.True(await showTask!);
        }
        finally
        {
            HeadlessAvalonia.RunOnUiThread(owner!.Close);
        }
    }

    [Fact]
    public async Task ShowDialogAsync_ClosedOwner_ReturnsFalseWithoutShowingDialog()
    {
        HeadlessAvalonia.EnsureInitialized();

        Window? owner = null;
        Window? dialog = null;
        Task<bool>? showTask = null;

        HeadlessAvalonia.RunOnUiThread(() =>
        {
            owner = new Window();
            owner.Show();
            owner.Close();
            dialog = new Window();
            showTask = DialogWindowHelper.ShowDialogAsync(owner, dialog);
        });

        Assert.False(await showTask!);
        Assert.False(IsVisibleOnUiThread(dialog!));

        HeadlessAvalonia.RunOnUiThread(dialog!.Close);
    }

    private static bool IsVisibleOnUiThread(Window window)
    {
        return HeadlessAvalonia.RunOnUiThread(() => window.IsVisible);
    }
}
