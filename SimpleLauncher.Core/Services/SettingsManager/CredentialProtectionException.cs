namespace SimpleLauncher.Core.Services.SettingsManager;

/// <summary>
///     Thrown when a credential cannot be protected for persistence. The save is aborted so an
///     existing stored credential is never silently overwritten with an empty or plain-text value.
/// </summary>
public sealed class CredentialProtectionException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="CredentialProtectionException" /> class.
    /// </summary>
    public CredentialProtectionException()
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="CredentialProtectionException" /> class with a message.
    /// </summary>
    /// <param name="message">The diagnostic message describing the protection failure.</param>
    public CredentialProtectionException(string message) : base(message)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="CredentialProtectionException" /> class.
    /// </summary>
    /// <param name="message">The diagnostic message describing the protection failure.</param>
    /// <param name="innerException">The credential-protector exception that caused the failure.</param>
    public CredentialProtectionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
