namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// An uploaded Artifact, as returned when its upload is completed, when getting it and in the list of Artifacts (mapped from the generated model, see <see cref="CloudApiMapping" />),
/// and as written with <c>--output json</c>. Umbraco Cloud's blob URL is left out: the public API returns it without a SAS token, so it can't be used to download the Artifact.
/// </summary>
internal sealed record ArtifactResponse
{
    public string ArtifactId { get; set; } = string.Empty;

    public string? FileName { get; set; }

    public long FileSize { get; set; }

    public DateTimeOffset? CreatedUtc { get; set; }

    public string? Description { get; set; }

    public string? Version { get; set; }

    public string? DetectedDeploymentType { get; set; }
}
