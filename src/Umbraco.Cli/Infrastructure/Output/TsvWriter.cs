using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// Writes a command result as tab-separated values, for <c>--output tsv</c>: one row per item of an <see cref="IListResult" />, otherwise one row.
/// </summary>
/// <remarks>
/// There's no header row. The columns are the scalar properties of the row's type, in the order of <c>--output json</c>; nested objects and
/// arrays are left out. The columns come from the type rather than from the values, so a value <c>--output json</c> leaves out (a null) is an
/// empty field, and every row has the same columns. Tabs and line breaks in a value become spaces. Every row ends in <c>\n</c>, on every OS.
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
            foreach (object? item in list.Items)
            {
                AppendRow(builder, JsonSerializer.SerializeToElement(item, itemTypeInfo), columns);
            }
        }
        else
        {
            AppendRow(builder, JsonSerializer.SerializeToElement(result, jsonTypeInfo), GetColumns(jsonTypeInfo));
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
            JsonValueKind.String => value.GetString()!.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty,
        };
}
