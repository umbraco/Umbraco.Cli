using System.Globalization;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// <c>umbraco cloud deployments list</c>: lists the Deployments of a project, newest first.
/// </summary>
internal sealed class ListCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly IOutput _output;

    public ListCommandHandler(IEnvironment environment, ICloudApiClient cloudApiClient, IOutput output)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _output = output;
    }

    public async Task<int> HandleAsync(ListCommandSettings settings, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, settings.Config);
        DeploymentPage page = await _cloudApiClient.ListDeploymentsAsync(credentials, settings.Paging.Skip, settings.Paging.Take, settings.Environment, cancellationToken);

        _output.Write(page, CliJsonContext.Default.DeploymentPage, result => FormatText(result, settings.Environment, settings.Paging));
        return ExitCodes.Success;
    }

    private static string FormatText(DeploymentPage page, string? environment, PagingSettings paging)
    {
        if (page.Deployments.Count == 0)
        {
            // Like the API client, an empty alias means no environment filter
            string target = string.IsNullOrEmpty(environment) ? string.Empty : $" to {environment}";
            return page.TotalItems == 0
                ? $"Umbraco Cloud has no deployments{target} for this project. Only deployments started through the CI/CD API are listed."
                : string.Create(CultureInfo.InvariantCulture, $"No deployments{target} after skipping {paging.Skip} (the project has {page.TotalItems}).");
        }

        return TextTable.Format(
                ["ID", "Environment", "State", "Created (UTC)", "Duration", "Artifact"],
                page.Deployments.Select(deployment => new[]
                {
                    deployment.DeploymentId,
                    TextTable.Cell(deployment.EnvironmentAlias),
                    TextTable.Cell(deployment.DeploymentState),
                    CloudText.FormatUtc(deployment.CreatedUtc),
                    FormatDuration(deployment),
                    TextTable.Cell(deployment.ArtifactId),
                }))
            + Paging.Describe(paging, page.Deployments.Count, page.TotalItems, "deployment", "deployments");
    }

    private static string FormatDuration(DeploymentSummary deployment)
        => deployment.CreatedUtc is DateTimeOffset created && deployment.CompletedUtc is DateTimeOffset completed && completed >= created
            ? Durations.Format(completed - created)
            : TextTable.Empty;
}
