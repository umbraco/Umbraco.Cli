namespace Umbraco.Cli.Cloud;

/// <summary>
/// What a command expects of the Deployment it writes as its result, which decides the exit code (see <see cref="DeploymentResultWriter" />).
/// </summary>
internal enum DeploymentOutcome
{
    /// <summary>
    /// Deployed to production (<c>deploy</c>, <c>show</c>): completed, or still running or awaiting a swap.
    /// </summary>
    Deployed,

    /// <summary>
    /// Deployed to the deployment slot (<c>deploy --slot</c>): awaiting a swap, or still running; completed means it went to production unchecked.
    /// </summary>
    AwaitingSwap,

    /// <summary>
    /// Swapped into production (<c>swap</c>): completed, or still being swapped.
    /// </summary>
    Swapped,

    /// <summary>
    /// Rejected (<c>reject</c>): failed in a way that leaves the previous Deployment in production, or still being rejected.
    /// </summary>
    Rejected,
}
