using System.Globalization;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Deployments;

/// <summary>
/// <c>umbraco cloud deployments list</c>: lists the Deployments of a project, newest first.
/// </summary>
internal sealed class DeploymentsListCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly EnvironmentAliasExplainer _explainer;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public DeploymentsListCommandHandler(IEnvironment environment, ICloudApiClient cloudApiClient, EnvironmentAliasExplainer explainer, IOutput output, IReporter reporter)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _explainer = explainer;
        _output = output;
        _reporter = reporter;
    }

    public async Task<int> HandleAsync(DeploymentsListCommandSettings settings, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment);
        DeploymentPage page = await _cloudApiClient.ListDeploymentsAsync(credentials, settings.Paging.Skip, settings.Paging.Take, settings.Environment, includeActive: false, cancellationToken);

        // No deployments at all to an alias the project doesn't have is a typo, not an empty history (an empty alias is no filter)
        if (page.TotalItems == 0
            && string.IsNullOrEmpty(settings.Environment) is false
            && await _explainer.ExplainAsync(credentials, settings.Environment, deploying: false, cancellationToken) is { } explained)
        {
            throw explained;
        }

        bool gitDeployments = page.Deployments.Any(deployment => DeploymentChanges.NeedsDeploymentType(IsCompleted(deployment), deployment.CloudRepositoryUpdated))
            && await DeploymentChanges.HasGitDeploymentsAsync(_cloudApiClient, credentials, _reporter, cancellationToken);
        bool?[] changes = [.. page.Deployments.Select(deployment => DeploymentChanges.Get(IsCompleted(deployment), deployment.CloudRepositoryUpdated, gitDeployments))];

        _output.Write(
            page,
            CliJsonContext.Default.DeploymentPage,
            result => FormatText(result, changes, settings.Environment, settings.Paging),
            Paging.DescribeNextPage(settings.Paging, page.Deployments.Count, page.TotalItems, "deployment", "deployments"));
        return ExitCodes.Success;
    }

    /// <summary>
    /// Formats the page as a table, with whether each Deployment changed its Environment (<c>null</c> when that isn't known, see <see cref="DeploymentChanges" />).
    /// </summary>
    private static string FormatText(DeploymentPage page, IReadOnlyList<bool?> changes, string? environment, PagingSettings paging)
    {
        if (page.Deployments.Count == 0)
        {
            // Like the API client, an empty alias means no environment filter
            string target = string.IsNullOrEmpty(environment) ? string.Empty : $" to {environment}";
            return page.TotalItems == 0
                ? $"Umbraco Cloud has no deployments{target} for this project. Only deployments started through the CI/CD API are listed."
                : string.Create(CultureInfo.InvariantCulture, $"No deployments{target} after skipping {paging.Skip} (the project has {page.TotalItems}).");
        }

        // Only shown when it's known for some Deployment, so artifact deployments don't get a column of dashes
        bool showChanges = changes.Any(change => change is not null);
        string[] changesHeader = showChanges ? ["Changes"] : [];
        return TextTable.Format(
                ["ID", "Environment", "State", "Created (UTC)", "Duration", .. changesHeader, "Artifact"],
                page.Deployments.Select((deployment, index) => FormatRow(deployment, showChanges ? changes[index] : null, showChanges)))
            + Paging.Describe(paging, page.Deployments.Count, page.TotalItems, "deployment", "deployments");
    }

    private static string[] FormatRow(DeploymentSummary deployment, bool? changes, bool showChanges)
    {
        string[] changesCell = showChanges ? [FormatChanges(changes)] : [];
        return
        [
            deployment.DeploymentId,
            TextTable.Cell(deployment.EnvironmentAlias),
            TextTable.Cell(deployment.DeploymentState),
            CloudText.FormatUtc(deployment.CreatedUtc),
            FormatDuration(deployment),
            .. changesCell,
            TextTable.Cell(deployment.ArtifactId),
        ];
    }

    private static bool IsCompleted(DeploymentSummary deployment) => DeploymentStates.IsCompleted(deployment.DeploymentState);

    private static string FormatChanges(bool? changes) => changes switch
    {
        true => "yes",
        false => "no",
        null => TextTable.Empty,
    };

    private static string FormatDuration(DeploymentSummary deployment)
        => deployment.CreatedUtc is DateTimeOffset created && deployment.CompletedUtc is DateTimeOffset completed && completed >= created
            ? Durations.Format(completed - created)
            : TextTable.Empty;
}
