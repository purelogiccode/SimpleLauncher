namespace SimpleLauncher.Core.Models;

/// <summary>
///     Classifies the outcome of an application operation so logging and UI decisions can be
///     made consistently at the operation boundary.
/// </summary>
public enum OperationOutcome
{
    /// <summary>The operation completed successfully.</summary>
    Success,

    /// <summary>The user supplied invalid or unsupported input, or canceled the operation.</summary>
    UserError,

    /// <summary>A required local resource or platform capability is unavailable.</summary>
    EnvironmentUnavailable,

    /// <summary>An external service returned an error, rate limit, or timed out.</summary>
    ExternalServiceFailure,

    /// <summary>An unexpected application defect occurred and should be reported as a bug.</summary>
    UnexpectedBug
}

/// <summary>
///     Represents the outcome of an operation, including a human-readable message and optional
///     exception details for diagnostics.
/// </summary>
/// <param name="Outcome">The outcome category.</param>
/// <param name="Message">The descriptive message for the operation result.</param>
/// <param name="Exception">The exception associated with a failure, when available.</param>
public sealed record OperationResult(OperationOutcome Outcome, string Message, Exception? Exception = null)
{
    /// <summary>Gets whether the operation succeeded.</summary>
    public bool IsSuccess => Outcome == OperationOutcome.Success;

    /// <summary>Gets whether the operation represents an unexpected application defect.</summary>
    public bool IsUnexpectedBug => Outcome == OperationOutcome.UnexpectedBug;

    /// <summary>Creates a successful result.</summary>
    /// <param name="message">Optional message describing the successful operation.</param>
    /// <returns>A success result.</returns>
    public static OperationResult Success(string message = "") => new(OperationOutcome.Success, message);

    /// <summary>Creates a user-error result.</summary>
    /// <param name="message">Message describing the user error.</param>
    /// <param name="exception">Optional exception details.</param>
    /// <returns>A user-error result.</returns>
    public static OperationResult UserError(string message, Exception? exception = null) =>
        new(OperationOutcome.UserError, message, exception);

    /// <summary>Creates an environment-unavailable result.</summary>
    /// <param name="message">Message describing the unavailable resource or capability.</param>
    /// <param name="exception">Optional exception details.</param>
    /// <returns>An environment-unavailable result.</returns>
    public static OperationResult EnvironmentUnavailable(string message, Exception? exception = null) =>
        new(OperationOutcome.EnvironmentUnavailable, message, exception);

    /// <summary>Creates an external-service-failure result.</summary>
    /// <param name="message">Message describing the external service failure.</param>
    /// <param name="exception">Optional exception details.</param>
    /// <returns>An external-service-failure result.</returns>
    public static OperationResult ExternalServiceFailure(string message, Exception? exception = null) =>
        new(OperationOutcome.ExternalServiceFailure, message, exception);

    /// <summary>Creates an unexpected-bug result.</summary>
    /// <param name="message">Message describing the unexpected failure.</param>
    /// <param name="exception">Optional exception details.</param>
    /// <returns>An unexpected-bug result.</returns>
    public static OperationResult UnexpectedBug(string message, Exception? exception = null) =>
        new(OperationOutcome.UnexpectedBug, message, exception);
}

/// <summary>
///     Represents the outcome of an operation that produces a value on success.
/// </summary>
/// <typeparam name="T">The result value type.</typeparam>
/// <param name="Outcome">The outcome category.</param>
/// <param name="Value">The value produced by the operation, when applicable.</param>
/// <param name="Message">The descriptive message for the operation result.</param>
/// <param name="Exception">The exception associated with a failure, when available.</param>
public sealed record OperationResult<T>(OperationOutcome Outcome, T? Value, string Message,
    Exception? Exception = null)
{
    /// <summary>Gets whether the operation succeeded.</summary>
    public bool IsSuccess => Outcome == OperationOutcome.Success;

    /// <summary>Gets whether the operation represents an unexpected application defect.</summary>
    public bool IsUnexpectedBug => Outcome == OperationOutcome.UnexpectedBug;

    /// <summary>Creates a successful result with a value.</summary>
    /// <param name="value">The produced value.</param>
    /// <param name="message">Optional message describing the successful operation.</param>
    /// <returns>A success result carrying the value.</returns>
    public static OperationResult<T> Success(T value, string message = "") =>
        new(OperationOutcome.Success, value, message);

    /// <summary>Creates a failure result from a non-generic operation result.</summary>
    /// <param name="result">The failure result to convert.</param>
    /// <param name="value">Optional value to retain with the failure.</param>
    /// <returns>A generic failure result.</returns>
    public static OperationResult<T> FromFailure(OperationResult result, T? value = default)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.IsSuccess)
            throw new ArgumentException("Cannot convert a successful result with FromFailure.", nameof(result));

        return new OperationResult<T>(result.Outcome, value, result.Message, result.Exception);
    }
}
