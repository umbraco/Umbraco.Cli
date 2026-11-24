namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// A swap or reject of the Deployment awaiting a swap on an Environment, sent as the body of <c>POST /v2/projects/{projectId}/deployments/swap</c> or <c>…/reject</c>.
/// </summary>
internal sealed record SlotDecisionRequest
{
    public required string TargetEnvironmentAlias { get; init; }

    /// <summary>
    /// Gets the Deployment that must be the one awaiting a swap (a guard: the API returns 409 Conflict otherwise), or <c>null</c> for whichever it is.
    /// </summary>
    public string? DeploymentId { get; init; }
}
