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
    /// Gets a value as a single-line cell: whitespace (including line breaks) is collapsed, and a missing value is <see cref="Empty" />.
    /// </summary>
    public static string Cell(string? value)
        => string.IsNullOrWhiteSpace(value) ? Empty : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
