using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using SimpleLauncher.Core.Interfaces;
using SimpleLauncher.Core.Models;
using SimpleLauncher.Core.Services.Dialogs;

namespace SimpleLauncher.Core.Services.HelpUser;

/// <summary>
///     Loads and parses the 'parameters.md' file into a list of system help entries.
/// </summary>
public partial class HelpUserManager
{
    // Resolve against the app base directory (not CWD): parameters.md ships next to
    // the executable, and depending on the working directory made the file appear
    // "missing" (modal reinstall dialog) whenever the app was launched from elsewhere.
    private static readonly string DefaultFilePath = Path.Combine(AppContext.BaseDirectory, "parameters.md");

    // Regex to match Markdown H2 headers: ## System Name
    private static readonly Regex HeaderRegex = MyRegex();
    private readonly string _filePath;
    private readonly ILogger _logger;
    private readonly IUserDialogService _messageBoxLibrary;
    private readonly IApplicationRecoveryService? _recovery;

    /// <summary>
    ///     Initializes a new instance of the <see cref="HelpUserManager" /> class.
    /// </summary>
    /// <param name="logErrors">The error logger.</param>
    /// <param name="messageBoxLibrary">The message box service for user notifications.</param>
    /// <param name="recovery">Optional host recovery actions for reinstall prompts.</param>
    /// <param name="filePath">Optional custom parameters.md path (test seam); defaults to the app directory.</param>
    public HelpUserManager(ILogger logErrors, IUserDialogService messageBoxLibrary,
        IApplicationRecoveryService? recovery = null, string? filePath = null)
    {
        _logger = logErrors;
        _messageBoxLibrary = messageBoxLibrary;
        _recovery = recovery;
        _filePath = string.IsNullOrWhiteSpace(filePath) ? DefaultFilePath : filePath;
    }

    /// <summary>
    ///     Gets the list of systems parsed from the 'parameters.md' file.
    /// </summary>
    public IList<SystemHelper> Systems { get; private set; } = [];

    /// <summary>
    ///     Loads 'parameters.md', parses its contents, and populates the <see cref="Systems" /> list.
    ///     Notifies the user through message boxes when the file is missing, empty, or invalid.
    /// </summary>
    public async Task LoadAsync()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                // Notify developer (expected user/environment condition: no bug report)
                const string contextMessage = "The file 'parameters.md' is missing.";
                _logger.Information(contextMessage);

                // Notify user
                await _messageBoxLibrary.FileParametersMdIsMissingAsync(_recovery);

                return;
            }

            string markdownContent;
            try
            {
                markdownContent = await File.ReadAllTextAsync(_filePath);
            }
            catch (Exception ex)
            {
                // Notify developer (expected user/environment condition: no bug report)
                const string contextMessage = "Unable to load 'parameters.md'. The file may be corrupted or in use.";
                _logger.Information(ex, contextMessage);

                // Notify user
                await _messageBoxLibrary.FailedToLoadParametersMdAsync(_recovery);

                return;
            }

            if (string.IsNullOrWhiteSpace(markdownContent))
            {
                // Notify developer (expected user/environment condition: no bug report)
                const string contextMessage = "The file 'parameters.md' is empty.";
                _logger.Information(contextMessage);

                // Notify user
                await _messageBoxLibrary.FileParametersMdIsEmptyAsync(_recovery);

                return;
            }

            var parsedSystems = ParseMarkdown(markdownContent);

            if (parsedSystems.Count == 0)
            {
                // Notify developer (expected user/environment condition: no bug report)
                const string contextMessage = "No valid systems found in 'parameters.md' after processing.";
                _logger.Information(contextMessage);

                // Notify user
                await _messageBoxLibrary.NoSystemInParametersMdAsync(_recovery);

                return;
            }

            Systems = parsedSystems;
        }
        catch (Exception ex)
        {
            // Notify developer
            const string contextMessage = "Unexpected error while loading 'parameters.md'.";
            _logger.Error(ex, contextMessage);

            // Notify user
            await _messageBoxLibrary.ErrorWhileLoadingParametersMdAsync(_recovery);
        }
    }

    /// <summary>
    ///     Synchronously loads and parses 'parameters.md'. Used by services whose callers need
    ///     the systems to be available immediately after construction (e.g. Avalonia help).
    ///     User notifications for error conditions are dispatched without blocking.
    /// </summary>
    public void LoadSynchronously()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                const string contextMessage = "The file 'parameters.md' is missing.";
                _logger.Information(contextMessage);
                Observe(_messageBoxLibrary.FileParametersMdIsMissingAsync(_recovery));
                return;
            }

            string markdownContent;
            try
            {
                markdownContent = File.ReadAllText(_filePath);
            }
            catch (Exception ex)
            {
                const string contextMessage = "Unable to load 'parameters.md'. The file may be corrupted or in use.";
                _logger.Information(ex, contextMessage);
                Observe(_messageBoxLibrary.FailedToLoadParametersMdAsync(_recovery));
                return;
            }

            if (string.IsNullOrWhiteSpace(markdownContent))
            {
                const string contextMessage = "The file 'parameters.md' is empty.";
                _logger.Information(contextMessage);
                Observe(_messageBoxLibrary.FileParametersMdIsEmptyAsync(_recovery));
                return;
            }

            var parsedSystems = ParseMarkdown(markdownContent);
            if (parsedSystems.Count == 0)
            {
                const string contextMessage = "No valid systems found in 'parameters.md' after processing.";
                _logger.Information(contextMessage);
                Observe(_messageBoxLibrary.NoSystemInParametersMdAsync(_recovery));
                return;
            }

            Systems = parsedSystems;
        }
        catch (Exception ex)
        {
            const string contextMessage = "Unexpected error while loading 'parameters.md'.";
            _logger.Error(ex, contextMessage);
            Observe(_messageBoxLibrary.ErrorWhileLoadingParametersMdAsync(_recovery));
        }

        void Observe(Task task)
        {
            _ = task.ContinueWith(completed => _logger.Error(completed.Exception,
                    "Failed to show the parameters.md notification dialog."),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    /// <summary>
    ///     Parses the Markdown content and extracts system information.
    /// </summary>
    /// <param name="markdownContent">The raw Markdown content.</param>
    /// <returns>A list of SystemHelper objects parsed from the Markdown.</returns>
    private static List<SystemHelper> ParseMarkdown(string markdownContent)
    {
        var systems = new List<SystemHelper>();
        var matches = HeaderRegex.Matches(markdownContent);

        for (var i = 0; i < matches.Count; i++)
        {
            var currentMatch = matches[i];
            var systemName = currentMatch.Groups[1].Value.Trim();

            // Skip the title header (e.g., "# List of Parameters to use in the 'system.xml'")
            // or any H2 that appears to be a title/instruction rather than a system
            if (systemName.StartsWith("List of Parameters", StringComparison.OrdinalIgnoreCase)) continue;

            // Calculate the content range for this system
            var contentStart = currentMatch.Index + currentMatch.Length;
            var contentEnd = i < matches.Count - 1
                ? matches[i + 1].Index
                : markdownContent.Length;
            var contentLength = contentEnd - contentStart;

            if (contentLength > 0)
            {
                var content = markdownContent.Substring(contentStart, contentLength).Trim();

                if (!string.IsNullOrWhiteSpace(content))
                {
                    systems.Add(new SystemHelper
                    {
                        SystemName = systemName,
                        SystemHelperText = NormalizeText(content)
                    });
                }
            }
        }

        return systems;
    }

    private static string NormalizeText(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";

        // First, normalize all line endings to \n
        text = text.Replace("\r\n", "\n").Replace("\r", "\n");

        // Split by normalized line endings and process
        return string.Join(Environment.NewLine,
            text.Split('\n')
                .Select(static line => line.TrimStart()));
    }

    [SuppressMessage("Meziantou.Analyzer", "MA0023:UseRegexOptionsExplicitCapture",
        Justification = "Capturing group is needed to extract the system name")]
    [GeneratedRegex(@"^##\s+(.+)$", RegexOptions.Multiline | RegexOptions.Compiled, 1000)]
    private static partial Regex MyRegex();
}