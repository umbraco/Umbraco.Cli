using System.Globalization;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Writes a Deployment as the command result and maps its state to the exit code, for the outcome the command expects.
/// </summary>
internal static class DeploymentResultWriter
{
    /// <summary>
    /// Writes the Deployment, with whether it changed its Environment (<c>null</c> when that isn't known, see <see cref="DeploymentChanges" />),
    /// and maps its state to the exit code for the outcome the command expects.
    /// </summary>
    public static int Write(DeploymentResponse deployment, bool? changes, IOutput output, IReporter reporter, DeploymentOutcome expected, TimeProvider timeProvider)
    {
        output.Write(deployment, CliJsonContext.Default.DeploymentResponse, result => FormatText(result, changes, expected, timeProvider));
        if (expected == DeploymentOutcome.Swapped)
        {
            if (deployment.IsFailed)
            {
                // Only exit DeploymentFailed when production definitely doesn't run this deployment, like a reject only succeeds then
                if (SlotFailureReasons.LeavesPreviousDeploymentLive(deployment.FailureReason))
                {
                    reporter.Error($"Deployment {deployment.DeploymentId} wasn't swapped into production.", SlotFailureReasons.Describe(deployment.FailureReason));
                    return ExitCodes.DeploymentFailed;
                }

                reporter.Error($"The swap of deployment {deployment.DeploymentId} failed, and production may run it.", SlotFailureReasons.Describe(deployment.FailureReason));
                return ExitCodes.Error;
            }

            return ExitCodes.Success;
        }

        if (expected == DeploymentOutcome.Rejected)
        {
            // Only a success when production definitely doesn't run this deployment
            if (deployment.IsCompleted)
            {
                reporter.Error($"A swap was carried out before the reject; deployment {deployment.DeploymentId} is live.");
                return ExitCodes.Error;
            }

            // Not waited for (--no-wait) while a swap is underway: the swap, not the reject, decides what production runs
            if (DeploymentStates.IsAwaitingSwap(deployment.DeploymentState) && deployment.SwapRequested)
            {
                reporter.Error(
                    $"Deployment {deployment.DeploymentId} is being swapped into production; it wasn't rejected.",
                    $"Run 'umbraco cloud deployments status --deployment-id {deployment.DeploymentId} --wait' to follow the swap.");
                return ExitCodes.Error;
            }

            if (deployment.IsFailed && SlotFailureReasons.LeavesPreviousDeploymentLive(deployment.FailureReason) is false)
            {
                reporter.Error($"Deployment {deployment.DeploymentId} wasn't rejected.", SlotFailureReasons.Describe(deployment.FailureReason));
                return ExitCodes.Error;
            }

            return ExitCodes.Success;
        }

        if (deployment.IsFailed)
        {
            reporter.Error($"Deployment {deployment.DeploymentId} failed.", $"See the status messages above, or run 'umbraco cloud deployments status --deployment-id {deployment.DeploymentId}'.");
            return ExitCodes.DeploymentFailed;
        }

        if (expected == DeploymentOutcome.AwaitingSwap && deployment.IsCompleted)
        {
            // A safety net: every worker supports deployment slots, so it shouldn't complete a slot deployment in production
            reporter.Error($"Deployment {deployment.DeploymentId} went to production instead of the deployment slot; it was not checked.");
            return ExitCodes.Error;
        }

        if (deployment.IsAwaitingSwap)
        {
            reporter.Info(SwapOrRejectHint(deployment.EnvironmentAlias ?? "<alias>"));
        }

        return ExitCodes.Success;
    }

    /// <summary>
    /// Says how to finish a Deployment awaiting a swap on the Environment with this alias.
    /// </summary>
    public static string SwapOrRejectHint(string alias)
        => $"Run 'umbraco cloud deployments swap -e {alias}' to swap it into production, or 'umbraco cloud deployments reject -e {alias}' to reject it.";

    private static string FormatText(DeploymentResponse deployment, bool? changes, DeploymentOutcome expected, TimeProvider timeProvider)
    {
        string text = $"Deployment {deployment.DeploymentId}";
        if (string.IsNullOrEmpty(deployment.ArtifactId) is false)
        {
            text += $" of artifact {deployment.ArtifactId}";
        }

        if (string.IsNullOrEmpty(deployment.EnvironmentAlias) is false)
        {
            text += $" to {deployment.EnvironmentAlias}";
        }

        text += $": {deployment.DeploymentState}";
        if (DeploymentStates.IsAwaitingSwap(deployment.DeploymentState) && deployment.SwapRequested)
        {
            text += " (being swapped into production)";
        }

        if (deployment.IsTerminal && deployment.CreatedUtc is DateTimeOffset created && deployment.CompletedUtc is DateTimeOffset completed && completed >= created)
        {
            text += $" in {Durations.Format(completed - created)}";
        }

        text += changes switch
        {
            true => ". It changed the environment.",
            false => ". It made no changes to the environment.",
            null => ".",
        };
        // A rejected deployment still reads as awaiting a swap until Umbraco Cloud carries out the reject, but it's no longer there to be checked
        if (deployment.IsAwaitingSwap && expected != DeploymentOutcome.Rejected)
        {
            if (string.IsNullOrEmpty(deployment.SlotUrl) is false)
            {
                text += $"\n  Check it at: {deployment.SlotUrl}";
            }

            if (deployment.SwapExpiresUtc is DateTimeOffset expires)
            {
                DateTimeOffset now = timeProvider.GetUtcNow();
                string local = TimeZoneInfo.ConvertTime(expires, timeProvider.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                text += expires > now ? $"\n  Expires:     {local} (in {Durations.Format(expires - now)})" : $"\n  Expires:     {local} (expired)";
            }
        }

        if (deployment.IsFailed && deployment.FailureReason is not null)
        {
            text += $"\n  {SlotFailureReasons.Describe(deployment.FailureReason)}";
        }

        return text;
    }
}
