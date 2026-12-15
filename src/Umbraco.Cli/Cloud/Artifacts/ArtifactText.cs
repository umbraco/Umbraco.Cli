using System.Text.RegularExpressions;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// Describes an uploaded Artifact in text output, shared by <c>artifacts create</c>, <c>artifacts list</c> and <c>artifacts show</c>.
/// </summary>
internal static partial class ArtifactText
{
    /// <summary>
    /// Gets the details of an Artifact, one label and value per line, for <c>artifacts show</c>. The labels match the columns of <c>artifacts list</c>,
    /// and the values are formatted the same way (stored text on one line without control characters, and <c>-</c> when missing).
    /// </summary>
    public static string Details(ArtifactResponse artifact) => TextTable.FormatDetails(
    [
        ("ID", TextTable.Cell(artifact.ArtifactId)),
        ("Created (UTC)", CloudText.FormatUtc(artifact.CreatedUtc)),
        ("File name", TextTable.Cell(artifact.FileName)),
        ("Size", ByteSize.Format(artifact.FileSize)),
        ("Type", FormatType(artifact.DetectedDeploymentType)),
        ("Version", TextTable.Cell(artifact.Version)),
        ("Description", TextTable.Cell(artifact.Description)),
    ]);

    /// <summary>
    /// Shows the detected deployment type with the values of <c>--type</c>.
    /// </summary>
    public static string FormatType(string? detectedDeploymentType) => detectedDeploymentType switch
    {
        DeploymentTypes.Artifact => "artifact",
        DeploymentTypes.Git => "git",
        _ => TextTable.Cell(detectedDeploymentType),
    };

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
    /// Gets how to deploy the uploaded Artifact to an environment, with <c>--skip-preserve-umbraco-cloud-json</c> when deploying it needs that
    /// (source code without a <c>.umbraco</c> file, see <see cref="UploadedArtifact.SkipPreserveUmbracoCloudJson" />).
    /// </summary>
    public static string DeployHint(string artifactId, bool skipPreserveUmbracoCloudJson = false)
        => $"Deploy it with: umbraco cloud deployments create --artifact-id {artifactId} --environment <alias>{(skipPreserveUmbracoCloudJson ? " --skip-preserve-umbraco-cloud-json" : string.Empty)}";

    // Also keeps a stored value from writing terminal escape sequences (ESC is a control character)
    private static string OneLine(string value) => WhitespaceOrControlPattern().Replace(value, " ").Trim();

    [GeneratedRegex(@"[\s\p{Cc}]+")]
    private static partial Regex WhitespaceOrControlPattern();
}
