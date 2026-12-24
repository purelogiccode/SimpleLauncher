using Avalonia.Threading;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia.Services.AvaloniaServices;

/// <summary>
///     Avalonia implementation of IDispatcherService — dispatches work to the UI thread.
/// </summary>
internal class AvaloniaDispatcherService : IDispatcherService
{
    private static Dispatcher UiDispatcher => Dispatcher.UIThread;

    public void Invoke(Action action)
    {
        if (UiDispatcher.CheckAccess())
            action();
        else
            UiDispatcher.Invoke(action);
    }

    public Task InvokeAsync(Action action)
    {
        if (UiDispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return UiDispatcher.InvokeAsync(action).GetTask();
    }

    public Task InvokeAsync(Func<Task> func)
    {
        if (UiDispatcher.CheckAccess()) return func();

        return UiDispatcher.InvokeAsync(func);
    }

    public Task<T> InvokeAsync<T>(Func<T> func)
    {
        if (UiDispatcher.CheckAccess())
            return Task.FromResult(func());

        return UiDispatcher.InvokeAsync(func).GetTask();
    }

    public bool CheckAccess() => UiDispatcher.CheckAccess();

    public void Post(Action action) => UiDispatcher.Post(action);
}