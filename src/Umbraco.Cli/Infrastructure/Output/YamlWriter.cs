using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// Writes a JSON value as a YAML block document, for <c>--output yaml</c>: the same keys, order and values as <c>--output json</c>.
/// </summary>
/// <remarks>
/// Strings are written plain only when no YAML 1.1 or 1.2 parser could read them as anything else (a number, a boolean, a null or a
/// timestamp); otherwise they're double-quoted, in printable ASCII with escapes as in <c>--output json</c>. Multi-line ASCII strings are literal
/// blocks (<c>|</c>), so a pipeline file or a log reads as it is. Every line ends in <c>\n</c>, on every OS.
/// </remarks>
internal static partial class YamlWriter
{
    private const int IndentSize = 2;

    private static readonly HashSet<string> ReservedWords = new(StringComparer.OrdinalIgnoreCase) { "y", "n", "yes", "no", "true", "false", "on", "off", "null" };

    public static string Write(JsonElement element)
    {
        var builder = new StringBuilder();
        if (element.ValueKind == JsonValueKind.Object && element.EnumerateObject().Any())
        {
            WriteMapping(builder, element, indent: 0, firstOnCurrentLine: false);
        }
        else if (element.ValueKind == JsonValueKind.Array && element.GetArrayLength() > 0)
        {
            WriteSequence(builder, element, indent: 0, firstOnCurrentLine: false);
        }
        else if (IsBlock(element))
        {
            WriteBlock(builder, element.GetString()!, indent: IndentSize);
        }
        else
        {
            builder.Append(FormatScalar(element)).Append('\n');
        }

        return builder.ToString();
    }

    /// <summary>
    /// Writes the properties of a non-empty object at <paramref name="indent" />; the first one on the current line when it follows a <c>- </c>.
    /// </summary>
    private static void WriteMapping(StringBuilder builder, JsonElement element, int indent, bool firstOnCurrentLine)
    {
        bool first = true;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!(first && firstOnCurrentLine))
            {
                builder.Append(' ', indent);
            }

            builder.Append(FormatString(property.Name)).Append(':');
            JsonElement value = property.Value;
            if (value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Any())
            {
                builder.Append('\n');
                WriteMapping(builder, value, indent + IndentSize, firstOnCurrentLine: false);
            }
            else if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0)
            {
                // A sequence in a mapping isn't indented further: its dashes count as indentation
                builder.Append('\n');
                WriteSequence(builder, value, indent, firstOnCurrentLine: false);
            }
            else
            {
                WriteScalarAfterIndicator(builder, value, indent + IndentSize);
            }

            first = false;
        }
    }

    /// <summary>
    /// Writes the items of a non-empty array with their dashes at <paramref name="indent" />; the first one on the current line when it follows a <c>- </c>.
    /// </summary>
    private static void WriteSequence(StringBuilder builder, JsonElement element, int indent, bool firstOnCurrentLine)
    {
        bool first = true;
        foreach (JsonElement item in element.EnumerateArray())
        {
            if (!(first && firstOnCurrentLine))
            {
                builder.Append(' ', indent);
            }

            builder.Append('-');
            if (item.ValueKind == JsonValueKind.Object && item.EnumerateObject().Any())
            {
                builder.Append(' ');
                WriteMapping(builder, item, indent + IndentSize, firstOnCurrentLine: true);
            }
            else if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() > 0)
            {
                builder.Append(' ');
                WriteSequence(builder, item, indent + IndentSize, firstOnCurrentLine: true);
            }
            else
            {
                WriteScalarAfterIndicator(builder, item, indent + IndentSize);
            }

            first = false;
        }
    }

    /// <summary>
    /// Writes a scalar or an empty collection after a <c>key:</c> or a <c>-</c>, with a literal block's lines at <paramref name="blockIndent" />.
    /// </summary>
    private static void WriteScalarAfterIndicator(StringBuilder builder, JsonElement value, int blockIndent)
    {
        builder.Append(' ');
        if (IsBlock(value))
        {
            WriteBlock(builder, value.GetString()!, blockIndent);
        }
        else
        {
            builder.Append(FormatScalar(value)).Append('\n');
        }
    }

    /// <summary>
    /// Writes a literal block scalar: its header (<c>|-</c>, <c>|</c> or <c>|+</c>, by how many line breaks the string ends in) and its lines.
    /// </summary>
    private static void WriteBlock(StringBuilder builder, string value, int indent)
    {
        string body = value.TrimEnd('\n');
        int trailingLineBreaks = value.Length - body.Length;
        builder.Append(trailingLineBreaks switch { 0 => "|-", 1 => "|", _ => "|+" }).Append('\n');
        foreach (string line in body.Split('\n'))
        {
            if (line.Length > 0)
            {
                builder.Append(' ', indent).Append(line);
            }

            builder.Append('\n');
        }

        builder.Append('\n', Math.Max(0, trailingLineBreaks - 1));
    }

    /// <summary>
    /// Whether a string is written as a literal block: it has a line break, is printable ASCII apart from line feeds and tabs (a block can't
    /// escape anything, and the output stays ASCII, see <see cref="Quote" />), and doesn't start with whitespace (which would need an
    /// indentation indicator).
    /// </summary>
    private static bool IsBlock(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string text = value.GetString()!;
        return text.Contains('\n')
            && text[0] is not (' ' or '\t' or '\n')
            && text.All(character => character is '\n' or '\t' or (>= ' ' and <= '~'));
    }

    private static string FormatScalar(JsonElement value)
        => value.ValueKind switch
        {
            JsonValueKind.String => FormatString(value.GetString()!),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Object => "{}",
            JsonValueKind.Array => "[]",
            _ => "null",
        };

    private static string FormatString(string value) => IsPlain(value) ? value : Quote(value);

    /// <summary>
    /// Writes a double-quoted YAML string in printable ASCII, as <c>--output json</c> does: anything else is escaped, a character outside the
    /// Basic Multilingual Plane (such as an emoji) as one <c>\U</c> escape, as parsers such as libyaml and go-yaml refuse escaped surrogates.
    /// Being ASCII, the output reads the same whatever encoding stdout has, such as a code page on Windows.
    /// </summary>
    private static string Quote(string value)
    {
        var builder = new StringBuilder(value.Length + 2).Append('"');
        for (int index = 0; index < value.Length; index++)
        {
            char character = value[index];
            switch (character)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case >= ' ' and <= '~':
                    builder.Append(character);
                    break;
                default:
                    if (char.IsHighSurrogate(character) && index + 1 < value.Length && char.IsLowSurrogate(value[index + 1]))
                    {
                        builder.Append(CultureInfo.InvariantCulture, $"\\U{char.ConvertToUtf32(character, value[index + 1]):X8}");
                        index++;
                    }
                    else
                    {
                        builder.Append(CultureInfo.InvariantCulture, $"\\u{(int)character:X4}");
                    }

                    break;
            }
        }

        return builder.Append('"').ToString();
    }

    /// <summary>
    /// Whether a string can be written without quotes: printable ASCII from a conservative set, not starting with a YAML indicator, without
    /// <c>": "</c> or a trailing space or colon, and not a word or number that YAML would read as another type.
    /// </summary>
    private static bool IsPlain(string value)
        => value.Length > 0
            && (char.IsAsciiLetterOrDigit(value[0]) || value[0] is '_' or '/' or '.' or '\\')
            && value.All(character => char.IsAsciiLetterOrDigit(character) || character is ' ' or '_' or '.' or '/' or '\\' or ':' or '?' or '=' or '&' or '%' or '+' or '(' or ')' or '@' or '-')
            && value[^1] is not (' ' or ':')
            && !value.Contains(": ", StringComparison.Ordinal)
            && !ReservedWords.Contains(value)
            && !OtherType().IsMatch(value);

    /// <summary>
    /// Numbers (decimal, hexadecimal, octal, binary, sexagesimal, with exponents and underscores), infinity, not-a-number and timestamps, as YAML
    /// 1.1 or 1.2 parsers read them.
    /// </summary>
    [GeneratedRegex(
        @"^(?:[-+]?[0-9][0-9_]*(?:\.[0-9_]*)?(?:e[-+]?[0-9]+)?|[-+]?\.[0-9][0-9_]*(?:e[-+]?[0-9]+)?|[-+]?\.(?:inf|nan)|0x[0-9a-f_]+|0o[0-7_]+|0b[01_]+|[-+]?[0-9][0-9_]*(?::[0-5]?[0-9])+(?:\.[0-9_]*)?|[0-9]{4}-[0-9]{1,2}-[0-9]{1,2}(?:[t ].*)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherType();
}
