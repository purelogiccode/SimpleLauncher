using System.Globalization;
using System.Text;

namespace SimpleLauncher.Core.Models;

/// <summary>
///     A piece of localized dialog text resolved when the dialog is shown. Text can be a
///     localization key with optional format arguments, literal runtime text (for example a
///     file name or error detail), or several such pieces concatenated in order.
/// </summary>
public sealed record UserDialogText
{
    private readonly IReadOnlyList<Segment> _segments;

    private UserDialogText(IReadOnlyList<Segment> segments)
    {
        _segments = segments;
    }

    /// <summary>
    ///     Creates dialog text from a localization key and optional composite-formatting arguments.
    /// </summary>
    /// <param name="key">The localization key.</param>
    /// <param name="arguments">Optional format arguments applied with the current culture.</param>
    /// <returns>The localized text piece.</returns>
    public static UserDialogText Localized(string key, params object?[] arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return new UserDialogText([new Segment(key, true, arguments is null ? [] : [.. arguments])]);
    }

    /// <summary>
    ///     Creates dialog text from a literal runtime string that is not looked up in a language pack.
    /// </summary>
    /// <param name="text">The literal text.</param>
    /// <returns>The literal text piece.</returns>
    public static UserDialogText Literal(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new UserDialogText([new Segment(text, false, [])]);
    }

    /// <summary>
    ///     Concatenates several text pieces in order without inserting separators.
    /// </summary>
    /// <param name="parts">The pieces to concatenate.</param>
    /// <returns>A text piece resolving to the concatenation of all supplied pieces.</returns>
    public static UserDialogText Concat(params UserDialogText[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Length == 0)
            throw new ArgumentException("At least one dialog text part is required.", nameof(parts));

        var segments = new List<Segment>();
        foreach (var part in parts)
        {
            ArgumentNullException.ThrowIfNull(part, nameof(parts));
            segments.AddRange(part._segments);
        }

        return new UserDialogText(segments);
    }

    /// <summary>
    ///     Resolves the text against the supplied localized value lookup.
    /// </summary>
    /// <param name="resolveLocalized">Looks up the localized text for a localization key.</param>
    /// <returns>The resolved text.</returns>
    public string Resolve(Func<string, string> resolveLocalized)
    {
        ArgumentNullException.ThrowIfNull(resolveLocalized);

        var builder = new StringBuilder();
        foreach (var segment in _segments)
            builder.Append(segment.Resolve(resolveLocalized));
        return builder.ToString();
    }

    /// <summary>
    ///     Compares two text pieces by value, including their localization keys, literal
    ///     strings and format arguments.
    /// </summary>
    /// <param name="other">The text piece to compare with.</param>
    /// <returns>True when both pieces resolve identically.</returns>
    public bool Equals(UserDialogText? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (_segments.Count != other._segments.Count) return false;

        for (var index = 0; index < _segments.Count; index++)
        {
            var left = _segments[index];
            var right = other._segments[index];
            if (left.IsLocalized != right.IsLocalized ||
                !string.Equals(left.Template, right.Template, StringComparison.Ordinal) ||
                !left.Arguments.SequenceEqual(right.Arguments))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Computes a content-based hash code matching <see cref="Equals(UserDialogText?)" />.
    /// </summary>
    /// <returns>The text piece's hash code.</returns>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var segment in _segments)
        {
            hash.Add(segment.IsLocalized);
            hash.Add(segment.Template, StringComparer.Ordinal);
            foreach (var argument in segment.Arguments)
                hash.Add(argument);
        }

        return hash.ToHashCode();
    }

    private sealed class Segment(string template, bool isLocalized, IReadOnlyList<object?> arguments)
    {
        internal string Template { get; } = template;
        internal bool IsLocalized { get; } = isLocalized;
        internal IReadOnlyList<object?> Arguments { get; } = arguments;

        internal string Resolve(Func<string, string> resolveLocalized)
        {
            var resolvedTemplate = IsLocalized ? resolveLocalized(Template) : Template;
            return Arguments.Count == 0
                ? resolvedTemplate
                : string.Format(CultureInfo.CurrentCulture, resolvedTemplate, [.. Arguments]);
        }
    }
}
