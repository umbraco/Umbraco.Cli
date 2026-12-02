using System.Net;
using System.Text.Json;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Artifacts;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Cloud.Deployments;

/// <summary>
/// <c>umbraco cloud deployments create</c>: starts a Deployment (uploading the Artifact first when needed) and waits for it.
/// </summary>
internal sealed class DeploymentsCreateCommandHandler
{
    public const string DefaultCommitMessage = "Deployed with Umbraco CLI";

    /// <summary>
    /// The Docker image tag to deploy with (optional). It decides which container image the Environment runs, so like the API URL it's only read
    /// from the process environment, never from a file: a file committed to a cloned repository can't change it.
    /// </summary>
    public const string DockerImageTagVariable = "UMBRACO_CLOUD_DOCKER_IMAGE_TAG";

    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly ArtifactUploader _uploader;
    private readonly DeploymentWaiter _waiter;
    private readonly EnvironmentAliasExplainer _explainer;
    private readonly IGit _git;
    private readonly IOutput _output;
    private readonly IReporter _reporter;
    private readonly TimeProvider _timeProvider;

    public DeploymentsCreateCommandHandler(
        IEnvironment environment,
        ICloudApiClient cloudApiClient,
        ArtifactUploader uploader,
        DeploymentWaiter waiter,
        EnvironmentAliasExplainer explainer,
        IGit git,
        IOutput output,
        IReporter reporter,
        TimeProvider timeProvider)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _uploader = uploader;
        _waiter = waiter;
        _explainer = explainer;
        _git = git;
        _output = output;
        _reporter = reporter;
        _timeProvider = timeProvider;
    }

    public async Task<int> HandleAsync(DeploymentsCreateCommandSettings settings, CancellationToken cancellationToken)
    {
        ArtifactSource? source = settings.ArtifactId is null ? settings.Source!.WithFullPaths(_environment.CurrentDirectory) : null;
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, settings.Config, source?.Directory);

        string? uploadedArtifactId = null;
        string artifactId;
        if (settings.ArtifactId is not null)
        {
            artifactId = settings.ArtifactId;
        }
        else
        {
            ArtifactResponse artifact = await _uploader.UploadAsync(credentials, source!, requireDotUmbraco: settings.SkipPreserveUmbracoCloudJson is false, cancellationToken);
            _reporter.Info(ArtifactText.Uploaded(artifact, includeSize: false));
            artifactId = uploadedArtifactId = artifact.ArtifactId;
        }

        string commitMessage = settings.Message
            ?? await _git.GetHeadSubjectAsync(_environment.CurrentDirectory, cancellationToken)
            ?? DefaultCommitMessage;

        string? dockerImageTag = _environment.GetVariable(DockerImageTagVariable) is { } tag && string.IsNullOrWhiteSpace(tag) is false ? tag.Trim() : null;
        if (dockerImageTag is not null)
        {
            _reporter.Info($"Using Docker image tag {dockerImageTag} from {DockerImageTagVariable}.");
        }

        var request = new StartDeploymentRequest
        {
            ArtifactId = artifactId,
            TargetEnvironmentAlias = settings.Environment,
            CommitMessage = commitMessage,
            NoBuildAndRestore = settings.NoBuildAndRestore,
            SkipVersionCheck = settings.SkipVersionCheck,
            SkipPreserveUmbracoCloudJson = settings.SkipPreserveUmbracoCloudJson,
            RunSchemaExtraction = settings.NoSchemaExtraction is false,
            DeployToSlot = settings.Slot,
            MaxSlotSwapWaitTimeMinutes = settings.MaxSwapWait is TimeSpan maxSwapWait ? (int)maxSwapWait.TotalMinutes : null,
            DockerImageTag = dockerImageTag,
        };

        DeploymentResponse deployment;
        try
        {
            deployment = await _cloudApiClient.StartDeploymentAsync(credentials, request, cancellationToken);
        }
        catch (CloudApiException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            throw await ExplainConflictAsync(credentials, settings.Environment, exception, cancellationToken);
        }
        catch (CloudApiException exception) when (EnvironmentAliasExplainer.MayBeTheAlias(exception.StatusCode))
        {
            // Only now are the environments looked up, to say when the alias is what's wrong
            string? retry = uploadedArtifactId is null ? null : $"Artifact {uploadedArtifactId} was uploaded; retry with --artifact-id {uploadedArtifactId}.";
            if (await _explainer.ExplainAsync(credentials, settings.Environment, deploying: true, cancellationToken, retry) is { } explained)
            {
                // The explanation replaces the API's error, which --verbose keeps in case the alias wasn't the whole story
                _reporter.Verbose(exception.Message);
                throw explained;
            }

            throw;
        }

        _reporter.Info($"Deployment {deployment.DeploymentId} to {settings.Environment} started.");

        if (settings.NoWait is false && deployment.IsTerminal is false)
        {
            deployment = await _waiter.WaitAsync(credentials, deployment.DeploymentId, settings.Timeout, stopAtAwaitingSwap: true, cancellationToken);
        }

        bool? changes = await DeploymentChanges.GetAsync(_cloudApiClient, credentials, deployment, _reporter, cancellationToken);
        return DeploymentResultWriter.Write(
            deployment with { ArtifactId = uploadedArtifactId ?? deployment.ArtifactId },
            changes,
            _output,
            _reporter,
            settings.Slot ? DeploymentOutcome.AwaitingSwap : DeploymentOutcome.Deployed,
            _timeProvider);
    }

    /// <summary>
    /// Says which Deployment blocks the Environment when it awaits a swap, so it can be swapped or rejected first; otherwise keeps the API's error.
    /// </summary>
    private async Task<CloudApiException> ExplainConflictAsync(CloudCredentials credentials, string environmentAlias, CloudApiException conflict, CancellationToken cancellationToken)
    {
        DeploymentResponse? blocking = null;
        try
        {
            string? deploymentId = await _cloudApiClient.GetLatestDeploymentIdAsync(credentials, environmentAlias, includeActive: true, cancellationToken);
            if (deploymentId is not null)
            {
                blocking = await _cloudApiClient.GetDeploymentAsync(credentials, deploymentId, lastModifiedUtc: null, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is CliException or HttpRequestException or JsonException
            || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested is false))
        {
            _reporter.Verbose($"Couldn't find the deployment that blocks {environmentAlias}: {exception.Message}");
        }

        if (blocking is null || blocking.IsAwaitingSwap is false)
        {
            return conflict;
        }

        return new CloudApiException(
            HttpStatusCode.Conflict,
            $"The deployment could not be started, because deployment {blocking.DeploymentId} to {environmentAlias} is awaiting a swap.",
            $"Run 'umbraco cloud deployments swap -e {environmentAlias}' or 'umbraco cloud deployments reject -e {environmentAlias}' first.");
    }
}
