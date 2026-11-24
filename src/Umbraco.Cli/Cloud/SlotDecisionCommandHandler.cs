using System.Net;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// <c>umbraco cloud deployments swap</c> and <c>reject</c>: swaps the Deployment awaiting a swap on an Environment into production, or rejects it, and waits for the outcome.
/// </summary>
internal sealed class SlotDecisionCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly DeploymentWaiter _waiter;
    private readonly IOutput _output;
    private readonly IReporter _reporter;
    private readonly TimeProvider _timeProvider;

    public SlotDecisionCommandHandler(
        IEnvironment environment,
        ICloudApiClient cloudApiClient,
        DeploymentWaiter waiter,
        IOutput output,
        IReporter reporter,
        TimeProvider timeProvider)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _waiter = waiter;
        _output = output;
        _reporter = reporter;
        _timeProvider = timeProvider;
    }

    public async Task<int> HandleAsync(SlotDecisionCommandSettings settings, SlotDecision decision, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, settings.Config);
        string? guard = settings.DeploymentId;

        // Swapping changes production, so without --deployment-id it says what goes live and sends that deployment as the guard:
        // only what was shown is swapped
        if (decision == SlotDecision.Swap && guard is null)
        {
            DeploymentResponse awaiting = await GetDeploymentAwaitingASwapAsync(credentials, settings.Environment, cancellationToken);
            _reporter.Info(DescribeWhatGoesLive(awaiting, settings.Environment));
            guard = awaiting.DeploymentId;
        }

        var request = new SlotDecisionRequest { TargetEnvironmentAlias = settings.Environment, DeploymentId = guard };
        DeploymentResponse deployment;
        try
        {
            deployment = decision == SlotDecision.Swap
                ? await _cloudApiClient.SwapDeploymentAsync(credentials, request, cancellationToken)
                : await _cloudApiClient.RejectDeploymentAsync(credentials, request, cancellationToken);
        }
        catch (CloudApiException conflict) when (conflict.StatusCode == HttpStatusCode.Conflict && guard is not null)
        {
            // A re-run (or a race): the guarded deployment was already swapped, rejected or expired, or is being swapped,
            // so carry on as if this request had been accepted, giving a re-run pipeline step the same exit code.
            // Only a deployment that reached the slot can have had that outcome: any other finished deployment says nothing about this swap or reject
            deployment = await _cloudApiClient.GetDeploymentAsync(credentials, guard, lastModifiedUtc: null, cancellationToken);
            bool swapUnderway = DeploymentStates.IsAwaitingSwap(deployment.DeploymentState) && deployment.SwapRequested;
            if ((deployment.IsTerminal is false && swapUnderway is false)
                || ReachedTheSlot(deployment) is false
                || IsToAnotherEnvironment(deployment, settings.Environment))
            {
                throw;
            }
        }

        DeploymentOutcome expected = decision == SlotDecision.Swap ? DeploymentOutcome.Swapped : DeploymentOutcome.Rejected;
        if (deployment.IsTerminal is false)
        {
            if (settings.NoWait)
            {
                // A reject doesn't mark the deployment, so 'show --wait' would stop at once, as it still awaits a swap
                _reporter.Info(decision == SlotDecision.Swap
                    ? $"Run 'umbraco cloud deployments show {deployment.DeploymentId} --wait' to follow it."
                    : $"Run 'umbraco cloud deployments show {deployment.DeploymentId}' to check it.");
            }
            else
            {
                deployment = await _waiter.WaitAsync(
                    credentials,
                    deployment.DeploymentId,
                    settings.Timeout,
                    stopAtAwaitingSwap: false,
                    cancellationToken,
                    followUp: decision == SlotDecision.Swap ? null : $"Run 'umbraco cloud deployments show {deployment.DeploymentId}' to check it.");
            }
        }

        bool? changes = await DeploymentChanges.GetAsync(_cloudApiClient, credentials, deployment, _reporter, cancellationToken);
        return DeploymentResultWriter.Write(deployment, changes, _output, _reporter, expected, _timeProvider);
    }

    private async Task<DeploymentResponse> GetDeploymentAwaitingASwapAsync(CloudCredentials credentials, string environmentAlias, CancellationToken cancellationToken)
    {
        string deploymentId = await _cloudApiClient.GetLatestDeploymentIdAsync(credentials, environmentAlias, includeActive: true, cancellationToken)
            ?? throw new CliException($"No deployment awaits a swap on {environmentAlias}.");

        DeploymentResponse deployment = await _cloudApiClient.GetDeploymentAsync(credentials, deploymentId, lastModifiedUtc: null, cancellationToken);
        if (IsToAnotherEnvironment(deployment, environmentAlias))
        {
            throw new CliException($"Deployment {deployment.DeploymentId} is to {deployment.EnvironmentAlias}, not {environmentAlias}.");
        }

        if (deployment.IsAwaitingSwap is false)
        {
            throw new CliException($"Deployment {deployment.DeploymentId} to {environmentAlias} isn't awaiting a swap (state: {DescribeState(deployment)}).");
        }

        return deployment;
    }

    private string DescribeWhatGoesLive(DeploymentResponse deployment, string environmentAlias)
    {
        var details = new List<string>();
        if (string.IsNullOrEmpty(deployment.ArtifactId) is false)
        {
            details.Add($"artifact {deployment.ArtifactId}");
        }

        if (string.IsNullOrEmpty(deployment.CommitMessage) is false)
        {
            details.Add($"\"{deployment.CommitMessage}\"");
        }

        if (deployment.CreatedUtc is DateTimeOffset created && _timeProvider.GetUtcNow() is DateTimeOffset now && now >= created)
        {
            details.Add($"deployed {Durations.Format(now - created)} ago");
        }

        string described = details.Count == 0 ? string.Empty : $" ({string.Join(", ", details)})";
        return $"Deployment {deployment.DeploymentId}{described} will be swapped into production on {environmentAlias}.";
    }

    /// <summary>
    /// Gets a value indicating whether the Deployment is to another Environment, so a guard naming it doesn't apply to this one.
    /// </summary>
    private static bool IsToAnotherEnvironment(DeploymentResponse deployment, string environmentAlias)
        => string.IsNullOrEmpty(deployment.EnvironmentAlias) is false && string.Equals(deployment.EnvironmentAlias, environmentAlias, StringComparison.OrdinalIgnoreCase) is false;

    /// <summary>
    /// Gets a value indicating whether the Deployment reached the deployment slot: Umbraco Cloud keeps its slot details, swap request and slot failure reason afterwards.
    /// </summary>
    private static bool ReachedTheSlot(DeploymentResponse deployment)
        => deployment.SwapRequested
            || string.IsNullOrEmpty(deployment.SlotUrl) is false
            || deployment.SwapExpiresUtc is not null
            || deployment.FailureReason is not null;

    private static string DescribeState(DeploymentResponse deployment)
        => DeploymentStates.IsAwaitingSwap(deployment.DeploymentState) && deployment.SwapRequested ? "being swapped into production" : deployment.DeploymentState;
}
