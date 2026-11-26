namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// The Environments of a project, as returned by <c>GET /v2/projects/{projectId}/environments</c> (mapped from the generated model, see <see cref="CloudApiMapping" />),
/// and as written with <c>--output json</c>.
/// </summary>
internal sealed record ProjectEnvironmentList
{
    public string? ProjectId { get; set; }

    public IReadOnlyList<ProjectEnvironment> Environments { get; set; } = [];
}

/// <summary>
/// An Environment of a project.
/// </summary>
internal sealed record ProjectEnvironment
{
    public string? Id { get; set; }

    /// <summary>
    /// The alias that <c>--environment</c> takes.
    /// </summary>
    public string Alias { get; set; } = string.Empty;

    public string? DisplayName { get; set; }

    /// <summary>
    /// One of <see cref="EnvironmentTypes" />, or <see langword="null" /> when Umbraco Cloud doesn't say.
    /// </summary>
    public string? Type { get; set; }

    /// <summary>
    /// The ID of the mainline Environment this one promotes to; <see langword="null" /> for Live and for flexible Environments.
    /// </summary>
    public string? NextEnvironmentId { get; set; }

    /// <summary>
    /// Whether a Deployment can target this Environment, given the project's deployment settings.
    /// </summary>
    public bool CanTarget { get; set; }

    /// <summary>
    /// The latest completed Deployment to this Environment through the CI/CD API (not necessarily what it runs now), or <see langword="null" /> when there's none.
    /// </summary>
    public LastCicdDeployment? LastCicdDeployment { get; set; }
}

/// <summary>
/// The latest completed Deployment to an Environment through the CI/CD API.
/// </summary>
internal sealed record LastCicdDeployment
{
    public string? DeploymentId { get; set; }

    public string? ArtifactId { get; set; }

    public DateTimeOffset? CompletedUtc { get; set; }
}

/// <summary>
/// The types of an Environment (<see cref="ProjectEnvironment.Type" />).
/// </summary>
internal static class EnvironmentTypes
{
    /// <summary>
    /// Part of the promotion chain that ends in Live.
    /// </summary>
    public const string Mainline = "Mainline";

    /// <summary>
    /// Outside the promotion chain.
    /// </summary>
    public const string Flexible = "Flexible";
}
