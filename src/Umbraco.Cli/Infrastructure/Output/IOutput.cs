using System.Text.Json.Serialization.Metadata;

namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// Writes the result of a command to stdout, in the format <c>--output</c> asks for (see <see cref="OutputFormat" />).
/// </summary>
internal interface IOutput
{
    /// <summary>
    /// Writes a command result.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="jsonTypeInfo">Its source-generated JSON metadata, from which every format but text is made.</param>
    /// <param name="formatText">Formats it for <c>--output text</c>.</param>
    /// <param name="pagingNote">
    /// For a page of a list that has more items: what was shown and how to get the next page, which <paramref name="formatText" /> shows too.
    /// <c>--output tsv</c> has no paging values (JSON and YAML have <c>totalItems</c>), so it's written to stderr there.
    /// </param>
    void Write<T>(T result, JsonTypeInfo<T> jsonTypeInfo, Func<T, string> formatText, string? pagingNote = null);
}
