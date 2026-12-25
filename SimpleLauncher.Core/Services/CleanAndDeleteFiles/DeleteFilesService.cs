using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Core.Services.CleanAndDeleteFiles;

/// <summary>
///     Provides file deletion with retry logic and permission handling.
/// </summary>
public class DeleteFilesService : IDeleteFilesService
{
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DeleteFilesService" /> class.
    /// </summary>
    /// <param name="logger">The logger used to record debug information.</param>
    /// <param name="timeProvider">Optional clock for retry delays; defaults to <see cref="TimeProvider.System" />.</param>
    public DeleteFilesService(ILogger logger, TimeProvider? timeProvider = null)
    {
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    ///     Attempts to delete a file synchronously with retry logic for locked files.
    /// </summary>
    /// <param name="filePath">The path of the file to delete.</param>
    public void TryDeleteFile(string filePath)
    {
        DeleteFiles.TryDeleteFile(filePath, _logger);
    }

    /// <summary>
    ///     Attempts to delete a file asynchronously with retry logic for locked files.
    /// </summary>
    /// <param name="filePath">The path of the file to delete.</param>
    /// <param name="cancellationToken">A token that cancels retry waits.</param>
    public Task TryDeleteFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        return DeleteFiles.TryDeleteFileAsync(filePath, _logger, cancellationToken, _timeProvider);
    }

    /// <summary>
    ///     Attempts to delete the given directory recursively, ignoring failures.
    /// </summary>
    /// <param name="directoryPath">The path of the directory to delete.</param>
    public void TryDeleteDirectory(string directoryPath)
    {
        DeleteFiles.TryDeleteDirectory(directoryPath, _logger);
    }
}
