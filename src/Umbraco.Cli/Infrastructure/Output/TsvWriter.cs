using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// Writes a command result as tab-separated values, for <c>--output tsv</c>: a header row, then one row per item of an <see cref="IListResult" />,
/// otherwise one row.
/// </summary>
/// <remarks>
/// The header row has the JSON names of the columns, which are the scalar properties of the row's type, in the order of <c>--output json</c>;
/// nested objects and arrays are left out. The columns come from the type rather than from the values, so a value <c>--output json</c> leaves
/// out (a null) is an empty field, every row has the same columns, and an empty list writes the header only. Control characters (such as tabs,
/// line breaks and escape sequences) in a value become spaces. Every row ends in <c>\n</c>, on every OS.
/// </remarks>
internal static class TsvWriter
{
    public static string Write<T>(T result, JsonTypeInfo<T> jsonTypeInfo)
    {
        var builder = new StringBuilder();
        if (result is IListResult list)
        {
            JsonTypeInfo itemTypeInfo = jsonTypeInfo.Options.GetTypeInfo(list.ItemType);
            IReadOnlyList<string> columns = GetColumns(itemTypeInfo);
            AppendHeader(builder, columns);
            foreach (object? item in list.Items)
            {
                AppendRow(builder, JsonSerializer.SerializeToElement(item, itemTypeInfo), columns);
            }
        }
        else
        {
            IReadOnlyList<string> columns = GetColumns(jsonTypeInfo);
            AppendHeader(builder, columns);
            AppendRow(builder, JsonSerializer.SerializeToElement(result, jsonTypeInfo), columns);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Gets the JSON names of the properties of <paramref name="typeInfo" /> whose values are scalars (not objects, arrays or dictionaries).
    /// </summary>
    private static IReadOnlyList<string> GetColumns(JsonTypeInfo typeInfo)
        => typeInfo.Properties
            .Where(property => property.Get is not null && typeInfo.Options.GetTypeInfo(property.PropertyType).Kind == JsonTypeInfoKind.None)
            .OrderBy(property => property.Order)
            .Select(property => property.Name)
            .ToList();

    private static void AppendHeader(StringBuilder builder, IReadOnlyList<string> columns) => builder.AppendJoin('\t', columns).Append('\n');

    private static void AppendRow(StringBuilder builder, JsonElement row, IReadOnlyList<string> columns)
    {
        for (int index = 0; index < columns.Count; index++)
        {
            if (index > 0)
            {
                builder.Append('\t');
            }

            if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty(columns[index], out JsonElement value))
            {
                builder.Append(FormatValue(value));
            }
        }

        builder.Append('\n');
    }

    private static string FormatValue(JsonElement value)
        => value.ValueKind switch
        {
            JsonValueKind.String => FormatString(value.GetString()!),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty,
        };

    /// <summary>
    /// Replaces control characters (tabs, line breaks, escape sequences and the rest) and the line and paragraph separators with spaces, so a
    /// value stays in its field and row, and nothing is written to a terminal or CI log that it would act on.
    /// </summary>
    private static string FormatString(string value)
        => string.Create(value.Length, value, static (span, source) =>
        {
            for (int index = 0; index < source.Length; index++)
            {
                char character = source[index];
                span[index] = char.IsControl(character) || character is (char)0x2028 or (char)0x2029 ? ' ' : character;
            }
        });
}
