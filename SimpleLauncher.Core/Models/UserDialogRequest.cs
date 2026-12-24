using System.Globalization;

namespace SimpleLauncher.Core.Models;

/// <summary>
///     Describes a localized message dialog using localization keys for its message and title.
///     The dialog service resolves the keys against the active language pack and formats any
///     supplied arguments, so new messages do not require new service methods.
/// </summary>
public sealed record UserDialogRequest
{
    /// <summary>
    ///     Initializes a new dialog request from localization keys.
    /// </summary>
    /// <param name="messageKey">Localization key for the primary message paragraph.</param>
    /// <param name="titleKey">Localization key for the dialog title.</param>
    /// <param name="buttons">Buttons displayed by the dialog.</param>
    /// <param name="image">Icon displayed by the dialog.</param>
    /// <param name="additionalMessageKeys">
    ///     Optional localization keys appended after the primary message as separate paragraphs.
    /// </param>
    /// <param name="arguments">
    ///     Optional arguments applied with numeric composite formatting (<c>{0}</c>, <c>{1}</c>, ...)
    ///     to each resolved message part.
    /// </param>
    public UserDialogRequest(
        string messageKey,
        string titleKey,
        MessageBoxButton buttons = MessageBoxButton.Ok,
        MessageBoxImage image = MessageBoxImage.Information,
        IReadOnlyList<string>? additionalMessageKeys = null,
        IReadOnlyList<object?>? arguments = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(titleKey);

        MessageKey = messageKey;
        TitleKey = titleKey;
        Buttons = buttons;
        Image = image;
        AdditionalMessageKeys = additionalMessageKeys is null ? [] : [..additionalMessageKeys];
        Arguments = arguments is null ? [] : [..arguments];

        foreach (var key in AdditionalMessageKeys)
            ArgumentException.ThrowIfNullOrWhiteSpace(key, nameof(additionalMessageKeys));
    }

    /// <summary>Localization key for the primary message paragraph.</summary>
    public string MessageKey { get; }

    /// <summary>Localization key for the dialog title.</summary>
    public string TitleKey { get; }

    /// <summary>Buttons displayed by the dialog.</summary>
    public MessageBoxButton Buttons { get; }

    /// <summary>Icon displayed by the dialog.</summary>
    public MessageBoxImage Image { get; }

    /// <summary>Additional localization keys appended after the primary message as separate paragraphs.</summary>
    public IReadOnlyList<string> AdditionalMessageKeys { get; }

    /// <summary>Optional numeric composite-formatting arguments applied to each resolved message part.</summary>
    public IReadOnlyList<object?> Arguments { get; }

    /// <summary>
    ///     Creates an informational dialog request with an OK button.
    /// </summary>
    /// <param name="messageKey">Localization key for the primary message paragraph.</param>
    /// <param name="titleKey">Localization key for the dialog title.</param>
    /// <param name="additionalMessageKeys">Optional localization keys appended as separate paragraphs.</param>
    /// <param name="arguments">Optional numeric composite-formatting arguments.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Info(
        string messageKey,
        string titleKey,
        IReadOnlyList<string>? additionalMessageKeys = null,
        IReadOnlyList<object?>? arguments = null)
    {
        return new UserDialogRequest(messageKey, titleKey, MessageBoxButton.Ok, MessageBoxImage.Information,
            additionalMessageKeys, arguments);
    }

    /// <summary>
    ///     Creates a warning dialog request with an OK button.
    /// </summary>
    /// <param name="messageKey">Localization key for the primary message paragraph.</param>
    /// <param name="titleKey">Localization key for the dialog title.</param>
    /// <param name="additionalMessageKeys">Optional localization keys appended as separate paragraphs.</param>
    /// <param name="arguments">Optional numeric composite-formatting arguments.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Warning(
        string messageKey,
        string titleKey,
        IReadOnlyList<string>? additionalMessageKeys = null,
        IReadOnlyList<object?>? arguments = null)
    {
        return new UserDialogRequest(messageKey, titleKey, MessageBoxButton.Ok, MessageBoxImage.Warning,
            additionalMessageKeys, arguments);
    }

    /// <summary>
    ///     Creates an error dialog request with an OK button.
    /// </summary>
    /// <param name="messageKey">Localization key for the primary message paragraph.</param>
    /// <param name="titleKey">Localization key for the dialog title.</param>
    /// <param name="additionalMessageKeys">Optional localization keys appended as separate paragraphs.</param>
    /// <param name="arguments">Optional numeric composite-formatting arguments.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Error(
        string messageKey,
        string titleKey,
        IReadOnlyList<string>? additionalMessageKeys = null,
        IReadOnlyList<object?>? arguments = null)
    {
        return new UserDialogRequest(messageKey, titleKey, MessageBoxButton.Ok, MessageBoxImage.Error,
            additionalMessageKeys, arguments);
    }

    /// <summary>
    ///     Creates a question dialog request with Yes/No buttons by default.
    /// </summary>
    /// <param name="messageKey">Localization key for the primary message paragraph.</param>
    /// <param name="titleKey">Localization key for the dialog title.</param>
    /// <param name="buttons">Buttons displayed by the dialog.</param>
    /// <param name="additionalMessageKeys">Optional localization keys appended as separate paragraphs.</param>
    /// <param name="arguments">Optional numeric composite-formatting arguments.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Question(
        string messageKey,
        string titleKey,
        MessageBoxButton buttons = MessageBoxButton.YesNo,
        IReadOnlyList<string>? additionalMessageKeys = null,
        IReadOnlyList<object?>? arguments = null)
    {
        return new UserDialogRequest(messageKey, titleKey, buttons, MessageBoxImage.Question,
            additionalMessageKeys, arguments);
    }

    /// <summary>
    ///     Resolves and formats the message paragraphs from the supplied localized value lookup.
    /// </summary>
    /// <param name="resolveLocalized">Looks up the localized text for a localization key.</param>
    /// <returns>The resolved message paragraphs joined by blank lines.</returns>
    public string ResolveMessage(Func<string, string> resolveLocalized)
    {
        ArgumentNullException.ThrowIfNull(resolveLocalized);

        var parts = new List<string>(1 + AdditionalMessageKeys.Count)
        {
            Format(resolveLocalized(MessageKey))
        };
        foreach (var key in AdditionalMessageKeys)
            parts.Add(Format(resolveLocalized(key)));

        return string.Join("\n\n", parts);
    }

    /// <summary>
    ///     Resolves the localized dialog title from the supplied localized value lookup.
    /// </summary>
    /// <param name="resolveLocalized">Looks up the localized text for a localization key.</param>
    /// <returns>The resolved title.</returns>
    public string ResolveTitle(Func<string, string> resolveLocalized)
    {
        ArgumentNullException.ThrowIfNull(resolveLocalized);
        return resolveLocalized(TitleKey);
    }

    /// <summary>
    ///     Compares two dialog requests by value, including the message key sequence and
    ///     format arguments, so equivalent requests match in tests and callers.
    /// </summary>
    /// <param name="other">The request to compare with.</param>
    /// <returns>True when both requests describe the same dialog.</returns>
    public bool Equals(UserDialogRequest? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Buttons == other.Buttons &&
               Image == other.Image &&
               string.Equals(MessageKey, other.MessageKey, StringComparison.Ordinal) &&
               string.Equals(TitleKey, other.TitleKey, StringComparison.Ordinal) &&
               AdditionalMessageKeys.SequenceEqual(other.AdditionalMessageKeys, StringComparer.Ordinal) &&
               Arguments.SequenceEqual(other.Arguments);
    }

    /// <summary>
    ///     Computes a content-based hash code matching <see cref="Equals(UserDialogRequest?)" />.
    /// </summary>
    /// <returns>The request's hash code.</returns>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(MessageKey, StringComparer.Ordinal);
        hash.Add(TitleKey, StringComparer.Ordinal);
        hash.Add(Buttons);
        hash.Add(Image);
        foreach (var key in AdditionalMessageKeys)
            hash.Add(key, StringComparer.Ordinal);
        foreach (var argument in Arguments)
            hash.Add(argument);
        return hash.ToHashCode();
    }

    private string Format(string template)
    {
        return Arguments.Count == 0
            ? template
            : string.Format(CultureInfo.CurrentCulture, template, [.. Arguments]);
    }
}
