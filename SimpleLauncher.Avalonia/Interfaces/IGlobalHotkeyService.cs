namespace SimpleLauncher.Avalonia.Interfaces;

/// <summary>
///     Platform adapter for the optional system-wide F8 screenshot hotkey.
/// </summary>
public interface IGlobalHotkeyService : IDisposable
{
    /// <summary>Gets whether the current platform supports a global hotkey.</summary>
    bool IsSupported { get; }

    /// <summary>Gets whether the F8 hotkey was registered successfully.</summary>
    bool IsRegistered { get; }

    /// <summary>Gets or sets the handler invoked when the F8 hotkey is pressed.</summary>
    Func<Task>? F8Pressed { get; set; }

    /// <summary>Registers the hotkey. Must be called from the UI thread.</summary>
    void Initialize();
}
