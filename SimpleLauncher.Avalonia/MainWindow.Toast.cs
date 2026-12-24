using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using SimpleLauncher.Avalonia.Models;

namespace SimpleLauncher.Avalonia;
internal partial class MainWindow
{
    #region Toast

    public void ShowToast(string title, string message, ToastType type = ToastType.Info)
    {
        var color = GetBrush(type switch
        {
            ToastType.Success => "NotificationSuccessBrush",
            ToastType.Warning => "NotificationWarningBrush",
            ToastType.Error => "NotificationErrorBrush",
            _ => "NotificationInfoBrush"
        }) ?? Brushes.Blue;

        var toast = new Border
        {
            Background = GetBrush("BgTertiaryBrush"),
            BorderBrush = color,
            BorderThickness = new Thickness(3, 0, 0, 0),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = title,
                        Foreground = GetBrush("TextPrimaryBrush"),
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 12
                    },
                    new TextBlock
                    {
                        Text = message,
                        Foreground = GetBrush("TextSecondaryBrush"),
                        FontSize = 11,
                        Margin = new Thickness(0, 2, 0, 0),
                        TextWrapping = TextWrapping.Wrap
                    }
                }
            }
        };

        ToastStack.IsVisible = true;
        ToastStack.Children.Add(toast);

        _ = DismissToastAsync(toast);
    }

    private IBrush? GetBrush(string key)
    {
        return this.TryFindResource(key, out var resource) ? resource as IBrush : null;
    }

    private async Task DismissToastAsync(Border toast)
    {
        // AV-23: the whole body is guarded — if MainWindow closes within the
        // 5s delay, the continuation must not touch the detached ToastStack
        // (previously an unobserved exception on a dead visual).
        try
        {
            await Task.Delay(5000);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                try
                {
                    if (!IsLoaded) return;

                    ToastStack.Children.Remove(toast);
                    if (ToastStack.Children.Count == 0) ToastStack.IsVisible = false;
                }
                catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
                {
                    // Window closed mid-dismissal — the toast dies with it.
                }
            });
        }
        catch (Exception ex)
        {
            _logger.Debug(ex, "Toast auto-dismissal skipped");
        }
    }

    #endregion
}
