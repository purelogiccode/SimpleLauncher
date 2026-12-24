using System.Globalization;

namespace SimpleLauncher.Core.Services.SettingsManager;

public partial class SettingsManagerService
{
    private readonly HashSet<string> _validAccentColors =
    [
        with(StringComparer.Ordinal),
        "Amber", "Blue", "Brown", "Cobalt", "Crimson", "Cyan", "Emerald", "Green", "Indigo", "Lime", "Magenta",
        "Maroon", "Mauve", "Olive", "OliveDrab", "Orange", "Pink", "Plum", "Purple", "Red", "Sienna", "SkyBlue",
        "Steel", "Taupe", "Teal", "Violet", "Yellow"
    ];

    private readonly HashSet<string> _validBaseThemes =
        [with(StringComparer.Ordinal), "Light", "Dark", "Adaptive", "HighContrast", "Midnight"];

    private readonly HashSet<string> _validButtonAspectRatio =
    [
        with(StringComparer.Ordinal),
        "Square", "Wider", "SuperWider", "SuperWider2", "Taller", "SuperTaller", "SuperTaller2"
    ];

    private readonly HashSet<string> _validFilenameDisplayModes =
        [with(StringComparer.Ordinal), "Original", "CleanUp", "NoFilename"];

    private readonly HashSet<string> _validFontSizes = [with(StringComparer.Ordinal), "Small", "Normal", "Big"];
    private readonly HashSet<int> _validGamesPerPage = [100, 200, 300, 400, 500, 1000, 10000, 1000000];
    private readonly HashSet<string> _validShowGames =
        [with(StringComparer.Ordinal), "ShowAll", "ShowWithCover", "ShowWithoutCover"];

    private readonly HashSet<string> _validStyleVariants = [with(StringComparer.Ordinal), "Default"];

    private readonly HashSet<int> _validThumbnailSizes =
        [50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 550, 600, 650, 700, 750, 800];

    private readonly HashSet<int> _validThumbnailSizesForSystem = [50, 100, 150];
    private readonly HashSet<string> _validViewModes = [with(StringComparer.Ordinal), "GridView", "ListView"];


    private int ValidateThumbnailSize(string value)
    {
        return int.TryParse(value, CultureInfo.InvariantCulture, out var p) && _validThumbnailSizes.Contains(p)
            ? p
            : 250;
    }

    private int ValidateThumbnailSizeForSystem(string value)
    {
        return int.TryParse(value, CultureInfo.InvariantCulture, out var p) && _validThumbnailSizesForSystem.Contains(p)
            ? p
            : 50;
    }

    private int ValidateGamesPerPage(string value)
    {
        return int.TryParse(value, CultureInfo.InvariantCulture, out var p) && _validGamesPerPage.Contains(p) ? p : 200;
    }

    private string ValidateShowGames(string value)
    {
        return _validShowGames.Contains(value) ? value : "ShowAll";
    }

    private string ValidateViewMode(string value)
    {
        return _validViewModes.Contains(value) ? value : "GridView";
    }

    private string ValidateButtonAspectRatio(string value)
    {
        return _validButtonAspectRatio.Contains(value) ? value : "Square";
    }

    private string ValidateFilenameDisplayMode(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "Original";

        return _validFilenameDisplayModes.Contains(value) ? value : "Original";
    }

    private string ValidateFontSize(string value)
    {
        return _validFontSizes.Contains(value) ? value : "Normal";
    }

    private string ValidateStyleVariant(string value)
    {
        return _validStyleVariants.Contains(value) ? value : "Default";
    }

    private string ValidateBaseTheme(string value)
    {
        return _validBaseThemes.Contains(value) ? value : "Dark";
    }

    private string ValidateAccentColor(string value)
    {
        return _validAccentColors.Contains(value) ? value : "Blue";
    }
}
