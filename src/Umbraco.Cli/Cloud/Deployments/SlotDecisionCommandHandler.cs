using System.Net;
using System.Text.Json;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Deployments;

/// <summary>
/// <c>umbraco cloud deployments swap</c> and <c>reject</c>: swaps the Deployment awaiting a swap on an Environment into production, or rejects it, and waits for the outcome.
/// </summary>
internal sealed class SlotDecisionCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly DeploymentWaiter _waiter;
    private readonly EnvironmentAliasExplainer _explainer;
    private readonly IOutput _output;
    private readonly IReporter _reporter;
    private readonly TimeProvider _timeProvider;

    public SlotDecisionCommandHandler(
        IEnvironment environment,
        ICloudApiClient cloudApiClient,
        DeploymentWaiter waiter,
        EnvironmentAliasExplainer explainer,
        IOutput output,
        IReporter reporter,
        TimeProvider timeProvider)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _waiter = waiter;
        _explainer = explainer;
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
            // A guard that can't be looked up (a typo, or a deployment of another project) keeps the conflict, which says what awaits the swap
            DeploymentResponse? guarded = await TryGetDeploymentAsync(credentials, guard, cancellationToken);
            if (guarded is null)
            {
                throw;
            }

            // A guard to another environment than --environment may mean the alias is the typo
            if (IsToAnotherEnvironment(guarded, settings.Environment))
            {
                throw await ExplainAliasAsync(credentials, settings.Environment, conflict, cancellationToken);
            }

            bool swapUnderway = DeploymentStates.IsAwaitingSwap(guarded.DeploymentState) && guarded.SwapRequested;
            if ((guarded.IsTerminal is false && swapUnderway is false) || ReachedTheSlot(guarded) is false)
            {
                throw;
            }

            deployment = guarded;
        }
        catch (CloudApiException exception) when (EnvironmentAliasExplainer.MayBeTheAlias(exception.StatusCode) || exception.StatusCode == HttpStatusCode.Conflict)
        {
            // The API also answers 409 when nothing awaits a swap on the environment, which is what an alias it doesn't have looks like
            throw await ExplainAliasAsync(credentials, settings.Environment, exception, cancellationToken);
        }

        DeploymentOutcome expected = decision == SlotDecision.Swap ? DeploymentOutcome.Swapped : DeploymentOutcome.Rejected;
        if (deployment.IsTerminal is false)
        {
            if (settings.NoWait)
            {
                // A reject doesn't mark the deployment, so 'show --wait' would stop at once, as it still awaits a swap
                _reporter.Info(decision == SlotDecision.Swap
                    ? $"Run 'umbraco cloud deployments status --deployment-id {deployment.DeploymentId} --wait' to follow it."
                    : $"Run 'umbraco cloud deployments status --deployment-id {deployment.DeploymentId}' to check it.");
            }
            else
            {
                deployment = await _waiter.WaitAsync(
                    credentials,
                    deployment.DeploymentId,
                    settings.Timeout,
                    stopAtAwaitingSwap: false,
                    cancellationToken,
                    followUp: decision == SlotDecision.Swap ? null : $"Run 'umbraco cloud deployments status --deployment-id {deployment.DeploymentId}' to check it.");
            }
        }

        bool? changes = await DeploymentChanges.GetAsync(_cloudApiClient, credentials, deployment, _reporter, cancellationToken);
        return DeploymentResultWriter.Write(deployment, changes, _output, _reporter, expected, _timeProvider);
    }

    private async Task<DeploymentResponse> GetDeploymentAwaitingASwapAsync(CloudCredentials credentials, string environmentAlias, CancellationToken cancellationToken)
    {
        string deploymentId = await _cloudApiClient.GetLatestDeploymentIdAsync(credentials, environmentAlias, includeActive: true, cancellationToken)
            ?? throw (await _explainer.ExplainAsync(credentials, environmentAlias, deploying: false, cancellationToken)
                ?? new CliException($"No deployment awaits a swap on {environmentAlias}."));

        DeploymentResponse deployment = await _cloudApiClient.GetDeploymentAsync(credentials, deploymentId, lastModifiedUtc: null, cancellationToken);
        if (IsToAnotherEnvironment(deployment, environmentAlias))
        {
            // As in a guarded conflict: after a rename, the deployments listed for the old alias carry the new one
            throw await _explainer.ExplainAsync(credentials, environmentAlias, deploying: false, cancellationToken)
                ?? new CliException($"Deployment {deployment.DeploymentId} is to {deployment.EnvironmentAlias}, not {environmentAlias}.");
        }

        if (deployment.IsAwaitingSwap is false)
        {
            throw new CliException($"Deployment {deployment.DeploymentId} to {environmentAlias} isn't awaiting a swap (state: {DescribeState(deployment)}).");
        }

        return deployment;
    }

    /// <summary>
    /// Gets the error that says the project has no Environment with the alias, when that's the case; otherwise the API's error.
    /// </summary>
    private async Task<CliException> ExplainAliasAsync(CloudCredentials credentials, string environmentAlias, CloudApiException error, CancellationToken cancellationToken)
        => await _explainer.ExplainAsync(credentials, environmentAlias, deploying: false, cancellationToken) ?? (CliException)error;

    private async Task<DeploymentResponse?> TryGetDeploymentAsync(CloudCredentials credentials, string deploymentId, CancellationToken cancellationToken)
    {
        try
        {
            return await _cloudApiClient.GetDeploymentAsync(credentials, deploymentId, lastModifiedUtc: null, cancellationToken);
        }
        catch (Exception exception) when (exception is CliException or HttpRequestException or JsonException
            || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested is false))
        {
            _reporter.Verbose($"Couldn't get deployment {deploymentId}: {exception.Message}");
            return null;
        }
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
