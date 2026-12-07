using System.Text;

namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// Formats rows as left-aligned columns for text output.
/// </summary>
internal static class TextTable
{
    public const string Empty = "-";

    /// <summary>
    /// Formats the header and rows, one line each (ending with a line break); the last column isn't padded, so lines don't end in spaces.
    /// </summary>
    public static string Format(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        List<IReadOnlyList<string>> lines = [headers, .. rows];
        int[] widths = [.. headers.Select((_, column) => lines.Max(line => line[column].Length))];

        var text = new StringBuilder();
        foreach (IReadOnlyList<string> line in lines)
        {
            text.AppendLine(string.Join("  ", line.Select((cell, column) => column == line.Count - 1 ? cell : cell.PadRight(widths[column]))));
        }

        return text.ToString();
    }

    /// <summary>
    /// Formats the details of one thing, one line per label and value (ending with a line break), with the values aligned after the longest label.
    /// </summary>
    public static string FormatDetails(IReadOnlyList<(string Label, string Value)> rows)
    {
        int width = rows.Max(row => row.Label.Length);

        var text = new StringBuilder();
        foreach ((string label, string value) in rows)
        {
            text.Append(label.PadRight(width)).Append("  ").AppendLine(value);
        }

        return text.ToString();
    }

    /// <summary>
    /// Gets a value as a single-line cell: whitespace (including line breaks) is collapsed, other control characters are dropped, and a missing value is <see cref="Empty" />.
    /// </summary>
    /// <remarks>
    /// Values such as artifact descriptions are given by whoever uploaded them, so control characters are dropped to stop escape sequences (clearing the screen, hyperlinks) from reaching the terminal or CI log.
    /// </remarks>
    public static string Cell(string? value)
    {
        string[] words = (value ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => string.Concat(word.Where(character => char.IsControl(character) is false)))
            .Where(word => word.Length > 0)
            .ToArray();

        return words.Length == 0 ? Empty : string.Join(' ', words);
    }
}
