using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Deployments;

/// <summary>
/// <c>umbraco cloud deployments status</c>: shows the status of a Deployment, optionally waiting for it.
/// </summary>
internal sealed class DeploymentsStatusCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly EnvironmentAliasExplainer _explainer;
    private readonly DeploymentWaiter _waiter;
    private readonly IOutput _output;
    private readonly IReporter _reporter;
    private readonly TimeProvider _timeProvider;

    public DeploymentsStatusCommandHandler(IEnvironment environment, ICloudApiClient cloudApiClient, EnvironmentAliasExplainer explainer, DeploymentWaiter waiter, IOutput output, IReporter reporter, TimeProvider timeProvider)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _explainer = explainer;
        _waiter = waiter;
        _output = output;
        _reporter = reporter;
        _timeProvider = timeProvider;
    }

    public async Task<int> HandleAsync(DeploymentsStatusCommandSettings settings, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, settings.Config);
        string deploymentId = settings.DeploymentId ?? await GetLatestDeploymentIdAsync(credentials, settings.Environment, cancellationToken);
        DeploymentResponse deployment = settings.Wait
            ? await _waiter.WaitAsync(credentials, deploymentId, settings.Timeout, stopAtAwaitingSwap: true, cancellationToken)
            : await _cloudApiClient.GetDeploymentAsync(credentials, deploymentId, lastModifiedUtc: null, cancellationToken);

        bool? changes = await DeploymentChanges.GetAsync(_cloudApiClient, credentials, deployment, _reporter, cancellationToken);
        return DeploymentResultWriter.Write(deployment, changes, _output, _reporter, DeploymentOutcome.Deployed, _timeProvider);
    }

    private async Task<string> GetLatestDeploymentIdAsync(CloudCredentials credentials, string? environmentAlias, CancellationToken cancellationToken)
    {
        string? deploymentId = await _cloudApiClient.GetLatestDeploymentIdAsync(credentials, environmentAlias, includeActive: true, cancellationToken);
        string target = environmentAlias is null ? string.Empty : $" to {environmentAlias}";
        if (deploymentId is null)
        {
            // Nothing to an alias the project doesn't have is a typo, not an empty history
            if (string.IsNullOrEmpty(environmentAlias) is false && await _explainer.ExplainAsync(credentials, environmentAlias, deploying: false, cancellationToken) is { } explained)
            {
                throw explained;
            }

            throw new CliException($"Umbraco Cloud has no deployments{target} for this project.", ExitCodes.Error, "Only deployments started through the CI/CD API are listed.");
        }

        _reporter.Info($"Showing the latest deployment{target}, {deploymentId}.");
        return deploymentId;
    }
}
