using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using SimpleLauncher.Avalonia.Models;
using SimpleLauncher.Avalonia.Views;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Services.AvaloniaServices;

internal class MessageBoxLibraryService : IMessageBoxLibraryService, IUserDialogAvailability
{
    private readonly LocalizationService _localization;
    private readonly IWindowContext _ctx;

    public MessageBoxLibraryService(IWindowContext c, LocalizationService localization)
    {
        _ctx = c;
        _localization = localization;
    }

    /// <inheritdoc />
    public bool HasDialogOwner => O is not null;

    /// <summary>
    ///     Displays a dialog described by localization keys, resolving the active language pack
    ///     and formatting any supplied arguments.
    /// </summary>
    public Task ShowAsync(UserDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var owner = O;
        if (owner is null) return Task.CompletedTask;

        return ShowAsync(owner,
            request.ResolveMessage(key => _localization.GetString(key)),
            request.ResolveTitle(key => _localization.GetString(key)),
            ToMessageButtons(request.Buttons), ToMessageIcon(request.Image));
    }

    /// <summary>
    ///     Displays a dialog described by localization keys and returns the selected button.
    /// </summary>
    public async Task<MessageBoxResult> ShowDialogAsync(UserDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var owner = O;
        if (owner is null) return MessageBoxResult.Cancel;

        return await ShowAsync(owner,
            request.ResolveMessage(key => _localization.GetString(key)),
            request.ResolveTitle(key => _localization.GetString(key)),
            ToMessageButtons(request.Buttons), ToMessageIcon(request.Image));
    }

    /// <summary>
    ///     The current owner window, or null when no window exists yet (e.g. startup
    ///     failures reported before the main window is shown). Never throws: every dialog
    ///     guards on <c>null</c>, and a throw here escaped those guards as an unobserved
    ///     task exception (bugs 67739/67737: "No window available").
    /// </summary>
    private Window? O
    {
        get
        {
            try
            {
                return _ctx.PlatformWindow as Window;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }
    }


    private async Task<MessageBoxResult> ShowAsync(
        Window? owner, string message, string caption,
        MessageButtons buttons, MessageIcon icon)
    {
        if (owner is null) return MessageBoxResult.Cancel;

        // Dialogs are thread-affine. Store scanners run on thread-pool threads and may report
        // an image download timeout from there; constructing the Avalonia window on a worker
        // thread throws "The calling thread cannot access this object because a different
        // thread owns it" (bugs 70837/70892). Always create and show the dialog on the UI thread.
        if (Dispatcher.UIThread.CheckAccess())
            return await MessageDialogWindow.ShowAsync(GetDialogOwner(owner), message, caption, buttons, icon,
                _localization);

        return await Dispatcher.UIThread.InvokeAsync(() =>
            MessageDialogWindow.ShowAsync(GetDialogOwner(owner), message, caption, buttons, icon, _localization));
    }

    private static MessageButtons ToMessageButtons(MessageBoxButton buttons)
    {
        return buttons switch
        {
            MessageBoxButton.Ok => MessageButtons.Ok,
            MessageBoxButton.OkCancel => MessageButtons.OkCancel,
            MessageBoxButton.YesNo => MessageButtons.YesNo,
            MessageBoxButton.YesNoCancel => MessageButtons.YesNoCancel,
            _ => throw new ArgumentOutOfRangeException(nameof(buttons), buttons, "Unsupported dialog button set.")
        };
    }

    private static MessageIcon ToMessageIcon(MessageBoxImage image)
    {
        return image switch
        {
            MessageBoxImage.None => MessageIcon.None,
            MessageBoxImage.Information => MessageIcon.Information,
            MessageBoxImage.Warning => MessageIcon.Warning,
            MessageBoxImage.Error => MessageIcon.Error,
            MessageBoxImage.Question => MessageIcon.Question,
            _ => throw new ArgumentOutOfRangeException(nameof(image), image, "Unsupported dialog image.")
        };
    }

    /// <summary>
    ///     WPF parity: <c>MessageBox.Show</c> without an explicit owner uses the active window.
    ///     Owning the dialog by the window that actually invoked it (Easy Mode, a config window)
    ///     keeps it above that modal child; always owning it by the MainWindow leaves the dialog
    ///     as a sibling transient on X11 and the window manager may stack it behind the child,
    ///     so the caller's loading overlay never clears (user-reported "Add System stuck").
    /// </summary>
    private static Window GetDialogOwner(Window owner)
    {
        if (!Dispatcher.UIThread.CheckAccess()) return owner;

        var windows = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?
            .Windows;
        if (windows is null) return owner;

        // Keep a visible caller as the owner: a dialog raised from a modal child must not
        // be reparented to the main window (which may be disabled behind that child).
        if (owner.IsVisible) return owner;

        var active = windows.FirstOrDefault(window => window.IsActive && window.IsVisible);
        if (active is not null) return active;

        // Never hand Avalonia a non-visible owner: ShowDialog throws
        // "Cannot show window with non-visible owner" (bug 70148).
        return windows.FirstOrDefault(window => window.IsVisible) ?? owner;
    }
}
