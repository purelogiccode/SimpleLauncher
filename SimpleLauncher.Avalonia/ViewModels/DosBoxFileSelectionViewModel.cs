using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Avalonia.ViewModels;

/// <summary>
///     ViewModel for the DosBoxFileSelectionWindow.
/// </summary>
internal partial class DosBoxFileSelectionViewModel : ObservableObject
{
    /// <summary>
    ///     Gets the collection of file items.
    /// </summary>
    public ObservableCollection<DosBoxFileItem> FileItems { get; private set; } = [];

    /// <summary>
    ///     Gets or sets the selected file item.
    /// </summary>
    public DosBoxFileItem? SelectedItem
    {
        get;
        set
        {
            if (SetProperty(ref field, value)) IsLaunchEnabled = value != null;
        }
    }

    /// <summary>
    ///     Gets or sets whether the launch button is enabled.
    /// </summary>
    public bool IsLaunchEnabled
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>
    ///     Gets the selected file path after dialog closes.
    /// </summary>
    public string SelectedFilePath { get; private set; } = "";

    /// <summary>Initializes the file items collection from the given file paths.</summary>
    /// <param name="filePaths">The list of file paths to display.</param>
    /// <param name="baseDirectory">The base directory used to compute relative paths.</param>
    public void Initialize(IList<string> filePaths, string baseDirectory)
    {
        var fileItems = filePaths.Select(path => new DosBoxFileItem
        {
            FullPath = path,
            DisplayName = Path.GetFileName(path),
            RelativePath = GetRelativePath(path, baseDirectory)
        }).ToList();

        FileItems = new ObservableCollection<DosBoxFileItem>(fileItems);
        OnPropertyChanged(nameof(FileItems));
    }

    /// <summary>
    ///     Event raised when the window should be closed with a dialog result.
    /// </summary>
    public event EventHandler<EventArgs<bool?>> DialogResultRequested = null!;

    [RelayCommand]
    private void Launch()
    {
        if (SelectedItem == null) return;

        SelectedFilePath = SelectedItem.FullPath;
        DialogResultRequested?.Invoke(this, new EventArgs<bool?>(true));
    }

    [RelayCommand]
    private void Cancel()
    {
        DialogResultRequested?.Invoke(this, new EventArgs<bool?>(false));
    }

    /// <summary>
    ///     Handles double-click on an item.
    /// </summary>
    public void OnItemDoubleClicked()
    {
        if (SelectedItem == null) return;

        SelectedFilePath = SelectedItem.FullPath;
        DialogResultRequested?.Invoke(this, new EventArgs<bool?>(true));
    }

    private static string GetRelativePath(string fullPath, string baseDirectory)
    {
        if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(baseDirectory)) return "";

        var dir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(dir)) return "";

        try
        {
            // Normalize both paths (separators, drive casing, trailing slash) before
            // computing the relative directory: on Windows GetDirectoryName returns
            // backslash paths while baseDirectory may be "d:/".
            var normalizedDir = Path.GetFullPath(dir);
            var normalizedBase = Path.GetFullPath(baseDirectory);

            if (string.Equals(Path.TrimEndingDirectorySeparator(normalizedDir),
                    Path.TrimEndingDirectorySeparator(normalizedBase), StringComparison.OrdinalIgnoreCase))
                return "";

            var relative = Path.GetRelativePath(normalizedBase, normalizedDir);
            return string.Equals(relative, ".", StringComparison.Ordinal) ? "" : relative;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException
                                       or UnauthorizedAccessException)
        {
            return "";
        }
    }
}