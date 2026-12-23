using Avalonia.Controls;
using Avalonia.Interactivity;
using SimpleLauncher.Core.Services.SettingsManager;

namespace SimpleLauncher.Avalonia.Services.Theme;

/// <summary>
///     Owns the Theme menu behavior: populates the accent-color submenu, reflects the saved
///     selection in check marks, and applies theme changes through <see cref="AvaloniaThemeService" />.
///     Extracted from <see cref="MainWindow" /> to keep the window focused on layout and lifecycle.
/// </summary>
internal sealed class ThemeMenuCoordinator
{
    private readonly MenuItem? _accentColorMenu;
    private readonly MenuItem? _baseThemeMenu;
    private readonly ILogger _logger;
    private readonly SettingsManagerService _settings;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ThemeMenuCoordinator" /> class.
    /// </summary>
    /// <param name="settings">The settings manager that stores the selected theme and accent.</param>
    /// <param name="baseThemeMenu">The base-theme submenu declared in XAML.</param>
    /// <param name="accentColorMenu">The accent-color submenu declared in XAML.</param>
    /// <param name="logger">The logger used for theme-change diagnostics.</param>
    public ThemeMenuCoordinator(SettingsManagerService settings, MenuItem? baseThemeMenu, MenuItem? accentColorMenu,
        ILogger logger)
    {
        _settings = settings;
        _baseThemeMenu = baseThemeMenu;
        _accentColorMenu = accentColorMenu;
        _logger = logger;
    }

    /// <summary>
    ///     Populates the accent-color submenu and applies the saved check marks. Safe to call
    ///     after the window has loaded so localized menu headers are available.
    /// </summary>
    public void Initialize()
    {
        if (_accentColorMenu is null || _baseThemeMenu is null) return;

        _accentColorMenu.Items.Clear();
        var currentAccent = _settings.AccentColor;
        foreach (var accent in AvaloniaThemeService.AccentColorNames)
        {
            var item = new MenuItem
            {
                Header = accent,
                Tag = accent,
                ToggleType = MenuItemToggleType.CheckBox,
                GroupName = "AccentGroup",
                IsChecked = string.Equals(accent, currentAccent, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += OnAccentColorClicked;
            _accentColorMenu.Items.Add(item);
        }

        var currentBase = _settings.BaseTheme;
        foreach (var item in _baseThemeMenu.Items.OfType<MenuItem>())
            item.IsChecked = string.Equals(item.Tag?.ToString(), currentBase, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Applies the base theme represented by the clicked menu item.</summary>
    /// <param name="item">The clicked base-theme menu item.</param>
    public void ApplyBaseTheme(MenuItem item)
    {
        if (_baseThemeMenu is null) return;
        var baseTheme = item.Tag?.ToString();
        if (string.IsNullOrWhiteSpace(baseTheme)) return;

        _settings.BaseTheme = baseTheme;
        _ = _settings.SaveAsync();
        AvaloniaThemeService.ApplyTheme(_settings.BaseTheme, _settings.AccentColor);
        _logger.Information("Base theme changed to {BaseTheme}", baseTheme);

        foreach (var child in _baseThemeMenu.Items.OfType<MenuItem>()) child.IsChecked = child == item;
    }

    /// <summary>Applies the accent color represented by the clicked menu item.</summary>
    /// <param name="item">The clicked accent-color menu item.</param>
    public void ApplyAccentColor(MenuItem item)
    {
        if (_accentColorMenu is null) return;
        var accent = item.Tag?.ToString();
        if (string.IsNullOrWhiteSpace(accent)) return;

        _settings.AccentColor = accent;
        _ = _settings.SaveAsync();
        AvaloniaThemeService.ApplyTheme(_settings.BaseTheme, _settings.AccentColor);
        _logger.Information("Accent color changed to {AccentColor}", accent);

        foreach (var child in _accentColorMenu.Items.OfType<MenuItem>()) child.IsChecked = child == item;
    }

    private void OnAccentColorClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item) ApplyAccentColor(item);
    }
}
