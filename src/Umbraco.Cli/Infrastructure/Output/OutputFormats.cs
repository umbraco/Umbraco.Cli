namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// The values <c>--output</c> accepts, and the <see cref="OutputFormat" /> of each.
/// </summary>
internal static class OutputFormats
{
    public static IReadOnlyList<string> Names { get; } = ["text", "json", "yaml", "yml", "tsv", "none"];

    public static OutputFormat Parse(string value)
        => value switch
        {
            "json" => OutputFormat.Json,
            "yaml" or "yml" => OutputFormat.Yaml,
            "tsv" => OutputFormat.Tsv,
            "none" => OutputFormat.None,
            _ => OutputFormat.Text,
        };
}
