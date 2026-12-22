using System.Collections;
using System.Text.Json.Serialization;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// The Environments of a project, as returned by <c>GET /v2/projects/{projectId}/environments</c> (mapped from the generated model, see <see cref="CloudApiMapping" />),
/// and as written with <c>--output json</c>.
/// </summary>
internal sealed record ProjectEnvironmentList : IListResult
{
    public string? ProjectId { get; set; }

    public IReadOnlyList<ProjectEnvironment> Environments { get; set; } = [];

    /// <summary>
    /// The project's deployment type from the same response: <see cref="DeploymentTypes.Git" />, <see cref="DeploymentTypes.Artifact" />, or <see langword="null" /> when Umbraco Cloud
    /// doesn't say. Left out of <c>--output json</c>, whose properties are a public contract of <c>umbraco cloud environments list</c>.
    /// </summary>
    [JsonIgnore]
    public string? DeploymentType { get; set; }

    Type IListResult.ItemType => typeof(ProjectEnvironment);

    IEnumerable IListResult.Items => Environments;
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

    /// <summary>
    /// The Environment's deployment slot, where a Deployment with <c>--slot</c> warms up before it's swapped into production; <see langword="null" /> when it has none,
    /// when the project uses Git deployments, or when Umbraco Cloud couldn't read it.
    /// </summary>
    public DeploymentSlot? DeploymentSlot { get; set; }
}

/// <summary>
/// The deployment slot of an Environment.
/// </summary>
internal sealed record DeploymentSlot
{
    public string? SlotName { get; set; }

    /// <summary>
    /// The URL of the site running in the slot.
    /// </summary>
    public string? PreviewUrl { get; set; }

    /// <summary>
    /// The Deployment warming up or waiting in the slot; <see langword="null" /> when the slot is empty.
    /// </summary>
    public DeploymentSlotDeployment? Deployment { get; set; }
}

/// <summary>
/// The Deployment warming up or waiting in a deployment slot.
/// </summary>
internal sealed record DeploymentSlotDeployment
{
    public string? DeploymentId { get; set; }

    public string? ArtifactId { get; set; }

    /// <summary>
    /// <c>WarmingUp</c>, <c>AwaitingSwap</c> or <c>Swapping</c>; <see langword="null" /> when Umbraco Cloud doesn't say.
    /// </summary>
    public string? State { get; set; }

    public DateTimeOffset? CreatedUtc { get; set; }

    /// <summary>
    /// When the Deployment expires if it isn't swapped; <see langword="null" /> while it's still warming up.
    /// </summary>
    public DateTimeOffset? SwapExpiresUtc { get; set; }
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
