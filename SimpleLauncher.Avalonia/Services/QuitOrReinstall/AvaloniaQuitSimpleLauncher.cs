using System.ComponentModel;
using System.Diagnostics;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Services;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.Services.QuitOrReinstall;

/// <summary>
///     Handles application shutdown and restart for the Avalonia port.
///     Port of the WPF QuitSimpleLauncher — Exit_Click routes here for a clean
///     shutdown instead of merely closing the window.
/// </summary>
internal class AvaloniaQuitSimpleLauncher
{
    private readonly IApplicationLifetime _applicationLifetime;
    private readonly ILogger _logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AvaloniaQuitSimpleLauncher" /> class.
    /// </summary>
    public AvaloniaQuitSimpleLauncher(ILogger logErrors, IApplicationLifetime applicationLifetime)
    {
        _logger = logErrors;
        _applicationLifetime = applicationLifetime;
    }

    /// <summary>
    ///     Restarts the application by launching a new process and shutting down the current one.
    /// </summary>
    public async Task RestartApplicationAsync(IMessageBoxLibraryService messageBox)
    {
        // Inside an AppImage Environment.ProcessPath points into the read-only squashfs
        // mount (/tmp/.mount_*/...); the launchable program is the outer .AppImage file.
        var processPath = PackagingEnvironment.AppImagePath ?? Environment.ProcessPath;
        if (processPath is null)
        {
            _logger.Debug("[AvaloniaQuitSimpleLauncher] Could not resolve the current process path; restart aborted");
            return;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = processPath,
            Arguments = "--restarting",
            UseShellExecute = true,
            WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory
        };

        try
        {
            _logger.Debug("[AvaloniaQuitSimpleLauncher] Starting a new application instance for restart");
            Process.Start(startInfo);
        }
        catch (Win32Exception ex) when (CheckApplicationControlPolicyService.IsOperationCanceledByUser(ex))
        {
            // Expected user-environment condition (e.g., canceled UAC/security prompt): not a bug.
            _logger.Information(ex, "Application restart was canceled by the user");

            // Notify user and don't shut down the current instance if the new one couldn't start
            await messageBox.ShowAsync(UserDialogRequest.Error("Failedtorestarttheapplication", "RestartError"));
            return;
        }
        catch (Exception ex)
        {
            // Notify developer
            _logger.Error(ex, "Failed to start new process during application restart");

            // Notify user
            await messageBox.ShowAsync(UserDialogRequest.Error("Failedtorestarttheapplication", "RestartError"));

            // Don't shut down the current instance if the new one couldn't start
            return;
        }

        // Shutdown the current instance
        _logger.Debug("[AvaloniaQuitSimpleLauncher] New instance started; shutting down the current instance");
        _applicationLifetime.Shutdown();
    }

    /// <summary>
    ///     Shuts down the application immediately (clean shutdown path used by Exit).
    /// </summary>
    public void SimpleQuitApplication()
    {
        _logger.Debug("[AvaloniaQuitSimpleLauncher] Application shutdown requested");
        _applicationLifetime.Shutdown();
    }

}
