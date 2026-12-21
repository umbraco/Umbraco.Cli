using System.Text.Json.Serialization.Metadata;

namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// Writes the result of a command to stdout, in the format <c>--output</c> asks for (see <see cref="OutputFormat" />).
/// </summary>
internal interface IOutput
{
    void Write<T>(T result, JsonTypeInfo<T> jsonTypeInfo, Func<T, string> formatText);
}
