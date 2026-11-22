namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// The environments of a project, as returned by <c>GET /v2/projects/{projectId}/environments</c>: only what the CLI reads.
/// </summary>
internal sealed record ProjectEnvironmentsResponse
{
    /// <summary>
    /// Gets how the project is deployed: <see cref="DeploymentTypes.Git" /> or <see cref="DeploymentTypes.Artifact" />.
    /// </summary>
    public string? DeploymentType { get; set; }
}
