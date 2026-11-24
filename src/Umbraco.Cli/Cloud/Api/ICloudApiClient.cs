namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// The Umbraco Cloud CI/CD API (v2).
/// </summary>
internal interface ICloudApiClient
{
    /// <summary>
    /// Uploads a zip file as an Artifact (never retried).
    /// </summary>
    Task<ArtifactResponse> UploadArtifactAsync(
        CloudCredentials credentials,
        string zipPath,
        string? description,
        string? version,
        IProgress<long>? progress,
        CancellationToken cancellationToken);

    /// <summary>
    /// Gets a page of the Artifacts uploaded to the project, newest first, without their blob URLs.
    /// </summary>
    Task<ArtifactPage> ListArtifactsAsync(CloudCredentials credentials, int skip, int take, CancellationToken cancellationToken);

    /// <summary>
    /// Starts a Deployment of an Artifact to an Environment (never retried, as a retry could queue a second Deployment).
    /// </summary>
    Task<DeploymentResponse> StartDeploymentAsync(CloudCredentials credentials, StartDeploymentRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the status of a Deployment, retrying transient failures. When <c>lastModifiedUtc</c> is set, only status messages after this time are returned.
    /// </summary>
    Task<DeploymentResponse> GetDeploymentAsync(CloudCredentials credentials, string deploymentId, DateTimeOffset? lastModifiedUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Gets a page of the Deployments started through the API, newest first (to the Environment with <c>environmentAlias</c>, when set).
    /// </summary>
    Task<DeploymentPage> ListDeploymentsAsync(CloudCredentials credentials, int skip, int take, string? environmentAlias, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the ID of the latest Deployment started through the API (to the Environment with <c>environmentAlias</c>, when set), or <c>null</c> when there's none.
    /// </summary>
    Task<string?> GetLatestDeploymentIdAsync(CloudCredentials credentials, string? environmentAlias, CancellationToken cancellationToken);

    /// <summary>
    /// Gets how the project is deployed (<see cref="DeploymentTypes" />), or <c>null</c> when Umbraco Cloud doesn't say.
    /// </summary>
    Task<string?> GetDeploymentTypeAsync(CloudCredentials credentials, CancellationToken cancellationToken);

    /// <summary>
    /// Gets the configuration of the project for local development against the environment with <paramref name="environmentAlias" />, or the API's default
    /// (the leftmost mainline environment) when it's <see langword="null" /> (see ADR 0010).
    /// </summary>
    /// <exception cref="Infrastructure.UsageException">The project has no environment with <paramref name="environmentAlias" />.</exception>
    /// <exception cref="CloudApiException">Umbraco Cloud rejected the request.</exception>
    Task<ProjectConfiguration> GetConfigurationAsync(CloudCredentials credentials, string? environmentAlias, CancellationToken cancellationToken);
}
