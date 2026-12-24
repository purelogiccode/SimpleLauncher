namespace SimpleLauncher.Core.Models;

/// <summary>
///     Describes a message dialog from localized or literal text pieces. The dialog service
///     resolves localization keys against the active language pack and formats supplied
///     arguments, so new messages do not require new service methods.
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
        : this(BuildKeyedParts(messageKey, titleKey, additionalMessageKeys, arguments),
            buttons, image)
    {
    }

    private UserDialogRequest((IReadOnlyList<UserDialogText> Messages, UserDialogText Title) content,
        MessageBoxButton buttons, MessageBoxImage image)
    {
        MessageParts = content.Messages;
        Title = content.Title;
        Buttons = buttons;
        Image = image;
    }

    /// <summary>Message paragraphs resolved and joined with blank lines when the dialog is shown.</summary>
    public IReadOnlyList<UserDialogText> MessageParts { get; }

    /// <summary>Dialog title resolved when the dialog is shown.</summary>
    public UserDialogText Title { get; }

    /// <summary>Buttons displayed by the dialog.</summary>
    public MessageBoxButton Buttons { get; }

    /// <summary>Icon displayed by the dialog.</summary>
    public MessageBoxImage Image { get; }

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
    ///     Creates a dialog request from explicitly composed localized/literal message and title pieces.
    /// </summary>
    /// <param name="message">The message paragraph.</param>
    /// <param name="title">The dialog title.</param>
    /// <param name="buttons">Buttons displayed by the dialog.</param>
    /// <param name="image">Icon displayed by the dialog.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Compose(
        UserDialogText message,
        UserDialogText title,
        MessageBoxButton buttons = MessageBoxButton.Ok,
        MessageBoxImage image = MessageBoxImage.Information)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(title);
        return new UserDialogRequest(([message], title), buttons, image);
    }

    /// <summary>
    ///     Creates an informational dialog request from composed localized/literal text.
    /// </summary>
    /// <param name="message">The message paragraph.</param>
    /// <param name="title">The dialog title.</param>
    /// <param name="additionalMessageParts">Optional extra paragraphs appended after the message.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Info(UserDialogText message, UserDialogText title,
        IReadOnlyList<UserDialogText>? additionalMessageParts = null)
    {
        return ComposeWithAdditional(message, title, MessageBoxButton.Ok, MessageBoxImage.Information,
            additionalMessageParts);
    }

    /// <summary>
    ///     Creates a warning dialog request from composed localized/literal text.
    /// </summary>
    /// <param name="message">The message paragraph.</param>
    /// <param name="title">The dialog title.</param>
    /// <param name="additionalMessageParts">Optional extra paragraphs appended after the message.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Warning(UserDialogText message, UserDialogText title,
        IReadOnlyList<UserDialogText>? additionalMessageParts = null)
    {
        return ComposeWithAdditional(message, title, MessageBoxButton.Ok, MessageBoxImage.Warning,
            additionalMessageParts);
    }

    /// <summary>
    ///     Creates an error dialog request from composed localized/literal text.
    /// </summary>
    /// <param name="message">The message paragraph.</param>
    /// <param name="title">The dialog title.</param>
    /// <param name="additionalMessageParts">Optional extra paragraphs appended after the message.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Error(UserDialogText message, UserDialogText title,
        IReadOnlyList<UserDialogText>? additionalMessageParts = null)
    {
        return ComposeWithAdditional(message, title, MessageBoxButton.Ok, MessageBoxImage.Error,
            additionalMessageParts);
    }

    /// <summary>
    ///     Creates a question dialog request from composed localized/literal text.
    /// </summary>
    /// <param name="message">The message paragraph.</param>
    /// <param name="title">The dialog title.</param>
    /// <param name="buttons">Buttons displayed by the dialog.</param>
    /// <param name="additionalMessageParts">Optional extra paragraphs appended after the message.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Question(UserDialogText message, UserDialogText title,
        MessageBoxButton buttons = MessageBoxButton.YesNo,
        IReadOnlyList<UserDialogText>? additionalMessageParts = null)
    {
        return ComposeWithAdditional(message, title, buttons, MessageBoxImage.Question, additionalMessageParts);
    }

    /// <summary>
    ///     Creates a dialog request from raw runtime message and title text (for example an
    ///     exception detail or user-entered value) without localization lookups.
    /// </summary>
    /// <param name="message">The literal message text.</param>
    /// <param name="title">The literal dialog title.</param>
    /// <param name="buttons">Buttons displayed by the dialog.</param>
    /// <param name="image">Icon displayed by the dialog.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Compose(
        string message,
        string title,
        MessageBoxButton buttons = MessageBoxButton.Ok,
        MessageBoxImage image = MessageBoxImage.Information)
    {
        return Compose(UserDialogText.Literal(message), UserDialogText.Literal(title), buttons, image);
    }

    /// <summary>
    ///     Creates a dialog request from explicitly composed localized/literal message paragraphs and title.
    /// </summary>
    /// <param name="messageParts">Message paragraphs joined with blank lines when shown.</param>
    /// <param name="title">The dialog title.</param>
    /// <param name="buttons">Buttons displayed by the dialog.</param>
    /// <param name="image">Icon displayed by the dialog.</param>
    /// <returns>The dialog request.</returns>
    public static UserDialogRequest Compose(
        IReadOnlyList<UserDialogText> messageParts,
        UserDialogText title,
        MessageBoxButton buttons = MessageBoxButton.Ok,
        MessageBoxImage image = MessageBoxImage.Information)
    {
        ArgumentNullException.ThrowIfNull(messageParts);
        ArgumentNullException.ThrowIfNull(title);
        if (messageParts.Count == 0)
            throw new ArgumentException("At least one message paragraph is required.", nameof(messageParts));

        var parts = new UserDialogText[messageParts.Count];
        for (var index = 0; index < messageParts.Count; index++)
        {
            parts[index] = messageParts[index] ??
                            throw new ArgumentException("Message paragraphs cannot be null.", nameof(messageParts));
        }

        return new UserDialogRequest((parts, title), buttons, image);
    }

    /// <summary>
    ///     Resolves and formats the message paragraphs from the supplied localized value lookup.
    /// </summary>
    /// <param name="resolveLocalized">Looks up the localized text for a localization key.</param>
    /// <returns>The resolved message paragraphs joined by blank lines.</returns>
    public string ResolveMessage(Func<string, string> resolveLocalized)
    {
        ArgumentNullException.ThrowIfNull(resolveLocalized);
        return string.Join("\n\n", MessageParts.Select(part => part.Resolve(resolveLocalized)));
    }

    /// <summary>
    ///     Resolves the localized dialog title from the supplied localized value lookup.
    /// </summary>
    /// <param name="resolveLocalized">Looks up the localized text for a localization key.</param>
    /// <returns>The resolved title.</returns>
    public string ResolveTitle(Func<string, string> resolveLocalized)
    {
        ArgumentNullException.ThrowIfNull(resolveLocalized);
        return Title.Resolve(resolveLocalized);
    }

    /// <summary>
    ///     Compares two dialog requests by value, including composed message/title pieces,
    ///     localization keys and format arguments, so equivalent requests match in tests and callers.
    /// </summary>
    /// <param name="other">The request to compare with.</param>
    /// <returns>True when both requests describe the same dialog.</returns>
    public bool Equals(UserDialogRequest? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return Buttons == other.Buttons &&
               Image == other.Image &&
               MessageParts.SequenceEqual(other.MessageParts) &&
               Title.Equals(other.Title);
    }

    /// <summary>
    ///     Computes a content-based hash code matching <see cref="Equals(UserDialogRequest?)" />.
    /// </summary>
    /// <returns>The request's hash code.</returns>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Buttons);
        hash.Add(Image);
        hash.Add(Title);
        foreach (var part in MessageParts)
            hash.Add(part);
        return hash.ToHashCode();
    }

    private static UserDialogRequest ComposeWithAdditional(
        UserDialogText message,
        UserDialogText title,
        MessageBoxButton buttons,
        MessageBoxImage image,
        IReadOnlyList<UserDialogText>? additionalMessageParts)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(title);

        if (additionalMessageParts is null || additionalMessageParts.Count == 0)
            return new UserDialogRequest(([message], title), buttons, image);

        var parts = new UserDialogText[1 + additionalMessageParts.Count];
        parts[0] = message;
        for (var index = 0; index < additionalMessageParts.Count; index++)
        {
            parts[index + 1] = additionalMessageParts[index] ??
                               throw new ArgumentException("Message paragraphs cannot be null.",
                                   nameof(additionalMessageParts));
        }

        return new UserDialogRequest((parts, title), buttons, image);
    }

    private static (IReadOnlyList<UserDialogText> Messages, UserDialogText Title) BuildKeyedParts(
        string messageKey,
        string titleKey,
        IReadOnlyList<string>? additionalMessageKeys,
        IReadOnlyList<object?>? arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(titleKey);

        var formatArguments = arguments is null ? [] : arguments.ToArray();
        var parts = new List<UserDialogText>
        {
            UserDialogText.Localized(messageKey, formatArguments)
        };
        if (additionalMessageKeys is not null)
        {
            foreach (var key in additionalMessageKeys)
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(key, nameof(additionalMessageKeys));
                parts.Add(UserDialogText.Localized(key, formatArguments));
            }
        }

        return (parts, UserDialogText.Localized(titleKey));
    }
}
