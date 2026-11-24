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
    /// Gets a value indicating whether to deploy to the environment's deployment slot, to be swapped into production or rejected afterwards.
    /// </summary>
    public bool DeployToSlot { get; init; }

    /// <summary>
    /// Gets how long the Deployment may await a swap before it expires (when not set, the API's default).
    /// </summary>
    public int? MaxSlotSwapWaitTimeMinutes { get; init; }

    /// <summary>
    /// The Docker image tag the Environment runs the deployed site with, or <c>null</c> to leave it to Umbraco Cloud.
    /// </summary>
    public string? DockerImageTag { get; init; }
}
