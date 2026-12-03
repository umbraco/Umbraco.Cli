namespace Umbraco.Cli.Cloud.Deployments;

/// <summary>
/// The options of <c>umbraco cloud deployments create</c>.
/// </summary>
internal sealed record DeploymentsCreateCommandSettings
{
    public string? ProjectId { get; init; }

    /// <summary>
    /// Gets the <c>umbraco-cloud.json</c> (or a folder containing it) to read the project ID from; defaults to the one of the Umbraco project in the repository.
    /// </summary>
    public string? Config { get; init; }

    /// <summary>
    /// Gets the uploaded Artifact to deploy.
    /// </summary>
    public required string ArtifactId { get; init; }

    public required string Environment { get; init; }

    public string? Message { get; init; }

    public bool NoBuildAndRestore { get; init; }

    public bool SkipVersionCheck { get; init; }

    public bool SkipPreserveUmbracoCloudJson { get; init; }

    public bool NoSchemaExtraction { get; init; }

    /// <summary>
    /// Gets a value indicating whether to deploy to the environment's deployment slot, to be swapped into production or rejected afterwards.
    /// </summary>
    public bool Slot { get; init; }

    /// <summary>
    /// Gets how long the Deployment may await a swap before it expires, in whole minutes (only with <see cref="Slot" />; when not set, the API's default).
    /// </summary>
    public TimeSpan? MaxSwapWait { get; init; }

    public bool NoWait { get; init; }

    public TimeSpan Timeout { get; init; } = DeploymentWaiter.DefaultTimeout;
}
