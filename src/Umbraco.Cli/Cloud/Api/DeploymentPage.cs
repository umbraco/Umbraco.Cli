using System.Collections;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// A page of the Deployments of a project, newest first, as returned by <c>GET /v2/projects/{projectId}/deployments</c> (mapped from the generated model, see <see cref="CloudApiMapping" />),
/// and as written with <c>--output json</c>.
/// </summary>
internal sealed record DeploymentPage : IListResult
{
    public string? ProjectId { get; set; }

    public int TotalItems { get; set; }

    public int SkippedItems { get; set; }

    public int TakenItems { get; set; }

    public IReadOnlyList<DeploymentSummary> Deployments { get; set; } = [];

    Type IListResult.ItemType => typeof(DeploymentSummary);

    IEnumerable IListResult.Items => Deployments;
}

/// <summary>
/// A Deployment in a <see cref="DeploymentPage" />: without status messages, but with its Artifact. The properties are named like those of <see cref="DeploymentResponse" />.
/// </summary>
internal sealed record DeploymentSummary
{
    public string DeploymentId { get; set; } = string.Empty;

    public string? ArtifactId { get; set; }

    public string? EnvironmentAlias { get; set; }

    public string DeploymentState { get; set; } = string.Empty;

    public DateTimeOffset? CreatedUtc { get; set; }

    public DateTimeOffset? CompletedUtc { get; set; }

    public DateTimeOffset? ModifiedUtc { get; set; }

    public bool? CloudRepositoryUpdated { get; set; }
}
