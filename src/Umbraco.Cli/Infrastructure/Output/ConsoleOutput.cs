using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// Writes command results to stdout in the <c>--output</c> format: the formatted text, one JSON object, the JSON result as YAML or as
/// tab-separated values, or nothing.
/// </summary>
internal sealed class ConsoleOutput : IOutput
{
    private readonly GlobalSettings _settings;
    private readonly TextWriter _stdout;

    public ConsoleOutput(GlobalSettings settings, TextWriter stdout)
    {
        _settings = settings;
        _stdout = stdout;
    }

    public void Write<T>(T result, JsonTypeInfo<T> jsonTypeInfo, Func<T, string> formatText)
    {
        switch (_settings.Output)
        {
            case OutputFormat.None:
                return;
            case OutputFormat.Json:
                _stdout.WriteLine(JsonSerializer.Serialize(result, jsonTypeInfo));
                break;
            case OutputFormat.Yaml:
                _stdout.Write(YamlWriter.Write(JsonSerializer.SerializeToElement(result, jsonTypeInfo)));
                break;
            case OutputFormat.Tsv:
                _stdout.Write(TsvWriter.Write(result, jsonTypeInfo));
                break;
            default:
                _stdout.WriteLine(formatText(result));
                break;
        }

        _stdout.Flush();
    }
}
