using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Polls a Deployment until it completes or fails (or awaits a swap, when asked), printing its new status messages.
/// </summary>
internal sealed class DeploymentWaiter
{
    /// <summary>
    /// The interval between status polls, which keeps well within the API limit of 10 calls per minute.
    /// </summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(25);

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(15);

    private readonly ICloudApiClient _cloudApiClient;
    private readonly TimeProvider _timeProvider;
    private readonly IReporter _reporter;

    public DeploymentWaiter(ICloudApiClient cloudApiClient, TimeProvider timeProvider, IReporter reporter)
    {
        _cloudApiClient = cloudApiClient;
        _timeProvider = timeProvider;
        _reporter = reporter;
    }

    /// <summary>
    /// Waits until the Deployment completes or fails, or, with <c>stopAtAwaitingSwap</c>, until it awaits a swap or reject (but not while it's being swapped).
    /// </summary>
    /// <remarks>
    /// <c>followUp</c> says what to run after a timeout or cancellation: by default <c>show --wait</c>, which can't follow a reject, as that doesn't mark the Deployment.
    /// </remarks>
    /// <exception cref="CliException">The timeout elapsed before the Deployment completed or failed (exit code 4).</exception>
    public async Task<DeploymentResponse> WaitAsync(
        CloudCredentials credentials,
        string deploymentId,
        TimeSpan timeout,
        bool stopAtAwaitingSwap,
        CancellationToken cancellationToken,
        string? followUp = null)
    {
        followUp ??= $"Run 'umbraco cloud deployments status --deployment-id {deploymentId} --wait' to keep waiting.";
        try
        {
            return await _reporter.TrackWaitAsync($"deployment {deploymentId}", sink => PollAsync(credentials, deploymentId, timeout, stopAtAwaitingSwap, followUp, sink, cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _reporter.Warning("Stopped waiting; the deployment continues on Umbraco Cloud.", followUp);
            throw;
        }
    }

    private async Task<DeploymentResponse> PollAsync(
        CloudCredentials credentials,
        string deploymentId,
        TimeSpan timeout,
        bool stopAtAwaitingSwap,
        string followUp,
        IStatusSink sink,
        CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = _timeProvider.GetUtcNow() + timeout;
        var seen = new HashSet<(DateTimeOffset Timestamp, string Message)>();
        DateTimeOffset? lastModified = null;
        string? lastState = null;

        while (true)
        {
            DeploymentResponse deployment = await _cloudApiClient.GetDeploymentAsync(credentials, deploymentId, lastModified, cancellationToken);
            if (deployment.DeploymentState != lastState)
            {
                lastState = deployment.DeploymentState;
                sink.State(deployment.DeploymentState);
            }

            foreach (DeploymentStatusMessage message in deployment.DeploymentStatusMessages.OrderBy(message => message.TimestampUtc))
            {
                if (seen.Add((message.TimestampUtc, message.Message)))
                {
                    sink.Message(message.TimestampUtc, message.Message);
                }

                if (lastModified is null || message.TimestampUtc > lastModified)
                {
                    lastModified = message.TimestampUtc;
                }
            }

            if (deployment.IsTerminal || (stopAtAwaitingSwap && deployment.IsAwaitingSwap))
            {
                return deployment;
            }

            TimeSpan remaining = deadline - _timeProvider.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                throw new CliException(
                    $"Timed out after {Durations.Format(timeout)} waiting for deployment {deploymentId} (state: {deployment.DeploymentState}); the deployment continues on Umbraco Cloud.",
                    ExitCodes.Timeout,
                    followUp);
            }

            await Task.Delay(remaining < PollInterval ? remaining : PollInterval, _timeProvider, cancellationToken);
        }
    }
}
