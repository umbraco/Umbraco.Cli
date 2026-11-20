namespace Umbraco.Cli.Cloud;

/// <summary>
/// What to do with the Deployment awaiting a swap on an Environment.
/// </summary>
internal enum SlotDecision
{
    Swap,
    Reject,
}

/// <summary>
/// The options of <c>umbraco cloud deployments swap</c> and <c>reject</c>.
/// </summary>
/// <param name="Environment">The alias of the Environment whose Deployment awaits a swap.</param>
/// <param name="DeploymentId">The Deployment that must be the one awaiting a swap (a guard), or <c>null</c> for whichever it is.</param>
/// <param name="ProjectId">The Umbraco Cloud project ID (<c>--project-id</c>), or <c>null</c> to resolve it.</param>
/// <param name="Config">The <c>umbraco-cloud.json</c> (or a folder containing it) to read the project ID from.</param>
/// <param name="NoWait">Whether to return once the swap or reject has been accepted.</param>
/// <param name="Timeout">How long to wait for the outcome.</param>
/// <param name="NonInteractive">Whether to never ask for confirmation (<c>swap</c> asks only in an interactive terminal).</param>
internal sealed record SlotDecisionCommandSettings(
    string Environment,
    string? DeploymentId,
    string? ProjectId,
    string? Config,
    bool NoWait,
    TimeSpan Timeout,
    bool NonInteractive);
