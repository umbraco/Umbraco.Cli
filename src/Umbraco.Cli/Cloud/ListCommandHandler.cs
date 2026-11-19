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
        DeploymentPage page = await Paging.GetAsync<DeploymentPage, DeploymentSummary>(
            settings.Paging,
            (skip, take) => _cloudApiClient.ListDeploymentsAsync(credentials, skip, take, settings.Environment, cancellationToken),
            page => page.Deployments,
            page => page.TotalItems,
            (last, all) => last with { TotalItems = Math.Max(last.TotalItems, all.Count), SkippedItems = 0, TakenItems = all.Count, Deployments = all });

        _output.Write(page, CliJsonContext.Default.DeploymentPage, result => FormatText(result, settings.Environment));
        return ExitCodes.Success;
    }

    private static string FormatText(DeploymentPage page, string? environment)
    {
        if (page.Deployments.Count == 0)
        {
            string target = environment is null ? string.Empty : $" to {environment}";
            return page.TotalItems == 0
                ? $"Umbraco Cloud has no deployments{target} for this project. Only deployments started through the CI/CD API are listed."
                : string.Create(CultureInfo.InvariantCulture, $"No deployments{target} after skipping {page.SkippedItems} (the project has {page.TotalItems}).");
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
            + Paging.Describe(page.SkippedItems, page.Deployments.Count, page.TotalItems, "deployment", "deployments");
    }

    private static string FormatDuration(DeploymentSummary deployment)
        => deployment.CreatedUtc is DateTimeOffset created && deployment.CompletedUtc is DateTimeOffset completed && completed >= created
            ? Durations.Format(completed - created)
            : TextTable.Empty;
}
