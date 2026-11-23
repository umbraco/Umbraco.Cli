using System.Text.Json;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Works out whether a completed Deployment changed its Environment, from <c>cloudRepositoryUpdated</c>.
/// </summary>
/// <remarks>
/// Only Git deployments update the Cloud repository: <c>cloudRepositoryUpdated</c> is always <c>false</c> for artifact deployments. So <c>true</c> means the Environment changed,
/// but <c>false</c> only means it didn't for a project with Git deployments. The deployment type is set on the project (not on its Deployments),
/// so it's only looked up when a completed Deployment says <c>false</c>.
/// </remarks>
internal static class DeploymentChanges
{
    /// <summary>
    /// Gets whether a Deployment needs the project's deployment type to tell whether it changed its Environment.
    /// </summary>
    public static bool NeedsDeploymentType(bool completed, bool? cloudRepositoryUpdated) => completed && cloudRepositoryUpdated is false;

    /// <summary>
    /// Gets whether a Deployment changed its Environment, or <c>null</c> when that isn't known: it isn't completed, Umbraco Cloud doesn't say, or it isn't a Git deployment.
    /// </summary>
    public static bool? Get(bool completed, bool? cloudRepositoryUpdated, bool gitDeployments) => (completed, cloudRepositoryUpdated) switch
    {
        (false, _) or (_, null) => null,
        (_, true) => true,
        _ => gitDeployments ? false : null,
    };

    /// <summary>
    /// Gets whether a Deployment changed its Environment, looking up the project's deployment type when needed (see <see cref="Get" />).
    /// </summary>
    public static async Task<bool?> GetAsync(ICloudApiClient cloudApiClient, CloudCredentials credentials, DeploymentResponse deployment, IReporter reporter, CancellationToken cancellationToken)
    {
        bool gitDeployments = NeedsDeploymentType(deployment.IsCompleted, deployment.CloudRepositoryUpdated)
            && await HasGitDeploymentsAsync(cloudApiClient, credentials, reporter, cancellationToken);
        return Get(deployment.IsCompleted, deployment.CloudRepositoryUpdated, gitDeployments);
    }

    /// <summary>
    /// Gets whether the project is deployed from its git repository. When Umbraco Cloud can't say, it's <c>false</c>,
    /// so the command still succeeds (a Deployment may already have completed) without claiming that nothing changed.
    /// </summary>
    public static async Task<bool> HasGitDeploymentsAsync(ICloudApiClient cloudApiClient, CloudCredentials credentials, IReporter reporter, CancellationToken cancellationToken)
    {
        try
        {
            return DeploymentTypes.IsGit(await cloudApiClient.GetDeploymentTypeAsync(credentials, cancellationToken));
        }
        catch (Exception exception) when (exception is CliException or HttpRequestException or JsonException
            || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested is false))
        {
            reporter.Verbose($"Could not get the project's deployment type, so whether deployments changed their environment isn't shown: {exception.Message}");
            return false;
        }
    }
}
