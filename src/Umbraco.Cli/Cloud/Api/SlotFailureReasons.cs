namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// Why a Deployment to the deployment slot failed, which says what production runs afterwards (a failed swap can leave either Deployment live).
/// </summary>
/// <remarks>
/// A reason added to the API after this client was generated reads as <c>null</c>, and counts as "may be live", like <see cref="SwapOutcomeUnknown" />.
/// </remarks>
internal static class SlotFailureReasons
{
    /// <summary>
    /// Rejected: production runs the previous Deployment.
    /// </summary>
    public const string Rejected = "Rejected";

    /// <summary>
    /// Not swapped or rejected in time: production runs the previous Deployment.
    /// </summary>
    public const string Expired = "Expired";

    /// <summary>
    /// The swap couldn't be carried out: production runs the previous Deployment.
    /// </summary>
    public const string SwapFailed = "SwapFailed";

    /// <summary>
    /// Swapped, failed its checks and swapped back: production runs the previous Deployment.
    /// </summary>
    public const string SwapRolledBack = "SwapRolledBack";

    /// <summary>
    /// Swapped, failed its checks and couldn't be swapped back: production runs this Deployment.
    /// </summary>
    public const string SwapRollbackFailed = "SwapRollbackFailed";

    /// <summary>
    /// The swap didn't finish in time: it's unknown which Deployment production runs.
    /// </summary>
    public const string SwapOutcomeUnknown = "SwapOutcomeUnknown";

    /// <summary>
    /// Gets a value indicating whether production definitely still runs the previous Deployment after a failure for this reason.
    /// </summary>
    public static bool LeavesPreviousDeploymentLive(string? reason) => reason is Rejected or Expired or SwapFailed or SwapRolledBack;

    /// <summary>
    /// Describes a failure for this reason in one sentence, saying what production runs.
    /// </summary>
    public static string Describe(string? reason) => reason switch
    {
        Rejected => "It was rejected; production still runs the previous deployment.",
        Expired => "It expired before it was swapped or rejected; production still runs the previous deployment.",
        SwapFailed => "The swap couldn't be carried out; production still runs the previous deployment.",
        SwapRolledBack => "It failed its checks after the swap and was swapped back; production still runs the previous deployment.",
        SwapRollbackFailed => "It failed its checks after the swap and couldn't be swapped back, so production runs it; verify the environment or contact support.",
        _ => "It's unknown which deployment production runs; verify the environment or contact support.",
    };
}
