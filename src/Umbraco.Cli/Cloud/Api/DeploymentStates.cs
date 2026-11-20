namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// The Deployment states the CLI acts on: the terminal ones, and <see cref="AwaitingSwap" /> (the others are Created, Pending, Queued and InProgress).
/// </summary>
internal static class DeploymentStates
{
    public const string Completed = "Completed";

    public const string Failed = "Failed";

    /// <summary>
    /// The Deployment is in the environment's deployment slot, to be swapped into production or rejected (or being swapped, once a swap is requested).
    /// </summary>
    public const string AwaitingSwap = "AwaitingSwap";

    public static bool IsCompleted(string state) => string.Equals(state, Completed, StringComparison.OrdinalIgnoreCase);

    public static bool IsFailed(string state) => string.Equals(state, Failed, StringComparison.OrdinalIgnoreCase);

    public static bool IsAwaitingSwap(string state) => string.Equals(state, AwaitingSwap, StringComparison.OrdinalIgnoreCase);
}
