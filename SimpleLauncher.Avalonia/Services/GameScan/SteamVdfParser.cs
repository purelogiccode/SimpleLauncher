using System.Text;
using SimpleLauncher.Core.Interfaces;

namespace SimpleLauncher.Avalonia.Services.GameScan;

/// <summary>
///     A simple parser for Valve's KeyValue (VDF) file format.
/// </summary>
internal class SteamVdfParser : ISteamVdfParser
{
    /// <summary>
    ///     Parses a Valve KeyValue (VDF) file into a nested dictionary of key/value pairs.
    ///     Supports quoted and unquoted keys/values (Source <c>gameinfo.txt</c> files mix both),
    ///     escaped characters, and inline or line-separated braces.
    /// </summary>
    /// <param name="filePath">The path to the VDF file to parse.</param>
    /// <param name="logErrors">The error logger used when parsing fails.</param>
    /// <param name="logger">The fallback logger used when logErrors is not provided.</param>
    /// <returns>A dictionary representing the parsed VDF content.</returns>
    public IDictionary<string, object> Parse(string filePath, ILogger? logErrors = null, ILogger? logger = null)
    {
        try
        {
            if (!File.Exists(filePath))
                return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            var content = File.ReadAllText(filePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(content))
                return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            var stack = new Stack<Dictionary<string, object>>();
            stack.Push(result);

            var tokens = Tokenize(content);
            for (var i = 0; i < tokens.Count;)
            {
                var token = tokens[i];

                if (token.Kind == VdfTokenKind.CloseBrace)
                {
                    if (stack.Count > 1)
                        stack.Pop();
                    i++;
                    continue;
                }

                if (token.Kind == VdfTokenKind.OpenBrace)
                {
                    // Stray opening brace without a preceding key.
                    i++;
                    continue;
                }

                var key = token.Text;
                var currentDict = stack.Peek();

                if (i + 1 < tokens.Count && tokens[i + 1].Kind == VdfTokenKind.OpenBrace)
                {
                    var newDict = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    currentDict[key] = newDict;
                    stack.Push(newDict);
                    i += 2;
                }
                else if (i + 1 < tokens.Count && tokens[i + 1].Kind == VdfTokenKind.Value)
                {
                    currentDict[key] = tokens[i + 1].Text;
                    i += 2;
                }
                else
                {
                    // A lone key (line-oriented block opener with the brace on the next
                    // line is already handled via the token stream; this is malformed input).
                    i++;
                }
            }

            return result;
        }
        catch (UnauthorizedAccessException)
        {
            // File is locked or inaccessible (e.g. another process has it open)
            // Return empty result without logging — this is expected in some environments
            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            // File is locked or unreadable
            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            if (logErrors != null)
                logErrors.Error(ex, $"[SteamVdfParser] Failed to parse VDF file: {filePath}");
            else
                logger?.Error(ex, $"[SteamVdfParser] Failed to parse VDF file: {filePath}");

            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    ///     Splits VDF text into tokens: quoted strings (unescaped in a single pass), unquoted
    ///     tokens (Source gameinfo.txt uses e.g. <c>game "My Mod"</c> and <c>SteamAppId 243730</c>),
    ///     and braces. Comments starting with <c>//</c> outside quotes are skipped.
    /// </summary>
    private static List<VdfToken> Tokenize(string content)
    {
        var tokens = new List<VdfToken>();
        var i = 0;
        var length = content.Length;

        while (i < length)
        {
            var c = content[i];

            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            if (c == '/' && i + 1 < length && content[i + 1] == '/')
            {
                i += 2;
                while (i < length && content[i] != '\n') i++;
                continue;
            }

            if (c == '{')
            {
                tokens.Add(new VdfToken("", VdfTokenKind.OpenBrace));
                i++;
                continue;
            }

            if (c == '}')
            {
                tokens.Add(new VdfToken("", VdfTokenKind.CloseBrace));
                i++;
                continue;
            }

            if (c == '"')
            {
                i++;
                var sb = new StringBuilder();
                while (i < length)
                {
                    var ch = content[i];
                    if (ch == '"')
                    {
                        i++;
                        break;
                    }

                    if (ch == '\\' && i + 1 < length)
                    {
                        // Single-pass unescape: a literal backslash in a Windows path is
                        // written as \\, so \\n means "\n" (backslash + n), not a newline.
                        var next = content[i + 1];
                        switch (next)
                        {
                            case '"':
                                sb.Append('"');
                                i += 2;
                                break;
                            case '\\':
                                sb.Append('\\');
                                i += 2;
                                break;
                            case 'n':
                                sb.Append('\n');
                                i += 2;
                                break;
                            case 't':
                                sb.Append('\t');
                                i += 2;
                                break;
                            default:
                                // Unrecognized escape (e.g. \D): keep both characters.
                                sb.Append('\\');
                                sb.Append(next);
                                i += 2;
                                break;
                        }

                        continue;
                    }

                    sb.Append(ch);
                    i++;
                }

                tokens.Add(new VdfToken(sb.ToString(), VdfTokenKind.Value));
                continue;
            }

            // Unquoted token: runs until whitespace, brace, quote, or a // comment.
            var start = i;
            while (i < length)
            {
                var ch = content[i];
                if (char.IsWhiteSpace(ch) || ch == '{' || ch == '}' || ch == '"') break;
                if (ch == '/' && i + 1 < length && content[i + 1] == '/') break;
                i++;
            }

            if (i > start)
                tokens.Add(new VdfToken(content[start..i], VdfTokenKind.Value));
            else
                i++; // Defensive: never stall on an unexpected character.
        }

        return tokens;
    }

    private enum VdfTokenKind
    {
        Value,
        OpenBrace,
        CloseBrace
    }

    private readonly record struct VdfToken(string Text, VdfTokenKind Kind);
}
