using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// Describes an uploaded Artifact in text output, shared by the <c>upload</c> and <c>deploy</c> commands.
/// </summary>
internal static class ArtifactText
{
    /// <summary>
    /// Gets <c>Artifact {id} uploaded (size, version {version}): "{description}".</c>, leaving out the size when <paramref name="includeSize" /> isn't set,
    /// and the version and description when Umbraco Cloud didn't store them (so the text shows what was saved, not what was passed).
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
            details.Add($"version {artifact.Version.Trim()}");
        }

        string text = $"Artifact {artifact.ArtifactId} uploaded";
        if (details.Count > 0)
        {
            text += $" ({string.Join(", ", details)})";
        }

        if (string.IsNullOrWhiteSpace(artifact.Description) is false)
        {
            text += $": \"{artifact.Description.Trim()}\"";
        }

        return text + ".";
    }
}
