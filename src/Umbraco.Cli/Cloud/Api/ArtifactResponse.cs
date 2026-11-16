namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// An uploaded Artifact, as returned by <c>POST /v2/projects/{projectId}/deployments/artifacts</c> (mapped from the generated model, see <see cref="CloudApiMapping" />), and as written with <c>--output json</c>.
/// </summary>
internal sealed record ArtifactResponse
{
    public string ArtifactId { get; set; } = string.Empty;

    public string? FileName { get; set; }

    public string? BlobUrl { get; set; }

    public long FileSize { get; set; }

    public DateTimeOffset? CreatedUtc { get; set; }

    public string? Description { get; set; }

    public string? Version { get; set; }

    public string? DetectedDeploymentType { get; set; }
}
