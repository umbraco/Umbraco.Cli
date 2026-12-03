using System.Text.RegularExpressions;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// Describes an uploaded Artifact in text output, shared by the <c>upload</c> and <c>deploy</c> commands.
/// </summary>
internal static partial class ArtifactText
{
    /// <summary>
    /// Gets <c>Artifact {id} uploaded (size, version {version}): "{description}".</c>, leaving out the size when <paramref name="includeSize" /> isn't set,
    /// and the version and description when Umbraco Cloud stored none (or only whitespace), as the text shows what was stored, not what was passed.
    /// The version and description are shown on one line: line breaks, other control characters and runs of whitespace become a single space, and the ends are trimmed.
    /// <c>-o json</c> gives them as stored.
    /// </summary>
    public static string Uploaded(ArtifactResponse artifact, bool includeSize)
    {
        var details = new List<string>(2);
        if (includeSize)
        {
            details.Add(ByteSize.Format(artifact.FileSize));
        }

        if (string.IsNullOrWhiteSpace(artifact.Version) is false)
        {
            details.Add($"version {OneLine(artifact.Version)}");
        }

        string text = $"Artifact {artifact.ArtifactId} uploaded";
        if (details.Count > 0)
        {
            text += $" ({string.Join(", ", details)})";
        }

        if (string.IsNullOrWhiteSpace(artifact.Description) is false)
        {
            text += $": \"{OneLine(artifact.Description)}\"";
        }

        return text + ".";
    }

    /// <summary>
    /// Gets how to deploy the uploaded Artifact to an environment.
    /// </summary>
    public static string DeployHint(string artifactId)
        => $"Deploy it with: umbraco cloud deployments create --artifact-id {artifactId} --environment <alias>";

    // Also keeps a stored value from writing terminal escape sequences (ESC is a control character)
    private static string OneLine(string value) => WhitespaceOrControlPattern().Replace(value, " ").Trim();

    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex WhitespaceOrControlPattern();
}
