using System.Collections;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// A page of the Artifacts uploaded to a project, newest first (Umbraco Cloud sorts them by creation time), as returned by <c>GET /v2/projects/{projectId}/deployments/artifacts</c> (mapped from the generated model, see <see cref="CloudApiMapping" />),
/// and as written with <c>--output json</c>.
/// </summary>
internal sealed record ArtifactPage : IListResult
{
    public string? ProjectId { get; set; }

    public int TotalItems { get; set; }

    public int SkippedItems { get; set; }

    public int TakenItems { get; set; }

    public IReadOnlyList<ArtifactResponse> Artifacts { get; set; } = [];

    Type IListResult.ItemType => typeof(ArtifactResponse);

    IEnumerable IListResult.Items => Artifacts;
}
