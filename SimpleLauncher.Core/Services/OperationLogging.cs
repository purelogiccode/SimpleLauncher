using SimpleLauncher.Core.Models;

namespace SimpleLauncher.Core.Services;

/// <summary>
///     Logs operation results at consistent levels: expected outcomes stay at Information or below,
///     while unexpected bugs are logged at Error so they reach the bug-report sink.
/// </summary>
internal static class OperationLogging
{
    /// <summary>
    ///     Logs a non-generic operation result at its outcome-appropriate level.
    /// </summary>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="result">The operation result to log.</param>
    public static void LogOperationResult(this ILogger logger, OperationResult result)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(result);

        switch (result.Outcome)
        {
            case OperationOutcome.Success:
                if (!string.IsNullOrWhiteSpace(result.Message)) logger.Debug(result.Message);
                break;
            case OperationOutcome.UnexpectedBug:
                if (result.Exception is not null) logger.Error(result.Exception, result.Message);
                else logger.Error(result.Message);
                break;
            default:
                if (result.Exception is not null) logger.Information(result.Exception, result.Message);
                else logger.Information(result.Message);
                break;
        }
    }

    /// <summary>
    ///     Logs a generic operation result at its outcome-appropriate level.
    /// </summary>
    /// <typeparam name="T">The result value type.</typeparam>
    /// <param name="logger">The logger to write to.</param>
    /// <param name="result">The operation result to log.</param>
    public static void LogOperationResult<T>(this ILogger logger, OperationResult<T> result)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(result);
        logger.LogOperationResult(new OperationResult(result.Outcome, result.Message, result.Exception));
    }
}
