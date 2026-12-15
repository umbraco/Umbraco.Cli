using System.Text.RegularExpressions;

namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// Fills the pipeline templates embedded under <c>Cloud/Pipelines/Templates</c>. A placeholder is <c>%%key%%</c>, which can't be mistaken for GitHub's <c>${{ }}</c>,
/// Azure DevOps' <c>$( )</c> or anything in the bash the templates run.
/// </summary>
internal static partial class PipelineTemplate
{
    private const string ResourcePrefix = "Pipelines/";

    /// <summary>
    /// Reads the embedded template <c>Pipelines/{resource}</c> and fills it as <see cref="Fill" /> does.
    /// </summary>
    /// <exception cref="InvalidOperationException">The template doesn't exist, or doesn't fit <paramref name="values" />.</exception>
    public static string Render(string resource, IReadOnlyDictionary<string, string> values) => Fill(Read(resource), values);

    /// <summary>
    /// Replaces each <c>%%key%%</c> in <paramref name="template" /> with its value, and makes the line endings <c>\n</c>, whatever the checkout gave the template.
    /// </summary>
    /// <exception cref="InvalidOperationException">A key has no placeholder, or a placeholder has no value: either is a bug in the caller or the template.</exception>
    public static string Fill(string template, IReadOnlyDictionary<string, string> values)
    {
        string result = template;
        foreach ((string key, string value) in values)
        {
            string placeholder = $"%%{key}%%";
            if (result.Contains(placeholder, StringComparison.Ordinal) is false)
            {
                throw new InvalidOperationException($"The template has no {placeholder}.");
            }

            result = result.Replace(placeholder, value, StringComparison.Ordinal);
        }

        if (Placeholder().Match(result) is { Success: true } leftover)
        {
            throw new InvalidOperationException($"The template's {leftover.Value} has no value.");
        }

        return result.ReplaceLineEndings("\n");
    }

    private static string Read(string resource)
    {
        string wanted = ResourcePrefix + resource;
        string? name = typeof(PipelineTemplate).Assembly.GetManifestResourceNames()
            .FirstOrDefault(candidate => string.Equals(candidate.Replace('\\', '/'), wanted, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"The pipeline template {wanted} isn't embedded.");

        using Stream stream = typeof(PipelineTemplate).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex("%%[A-Za-z]+%%")]
    private static partial Regex Placeholder();
}
