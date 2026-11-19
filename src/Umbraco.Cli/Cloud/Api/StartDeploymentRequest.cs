namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// The options of a Deployment to start, sent as the body of <c>POST /v2/projects/{projectId}/deployments</c> (see <see cref="CloudApiMapping" />).
/// </summary>
internal sealed record StartDeploymentRequest
{
    public required string ArtifactId { get; init; }

    public required string TargetEnvironmentAlias { get; init; }

    public required string CommitMessage { get; init; }

    public bool NoBuildAndRestore { get; init; }

    public bool SkipVersionCheck { get; init; }

    public bool SkipPreserveUmbracoCloudJson { get; init; }

    public bool RunSchemaExtraction { get; init; } = true;

    /// <summary>
    /// The Docker image tag the Environment runs the deployed site with, or <c>null</c> to leave it to Umbraco Cloud.
    /// </summary>
    public string? DockerImageTag { get; init; }
}
