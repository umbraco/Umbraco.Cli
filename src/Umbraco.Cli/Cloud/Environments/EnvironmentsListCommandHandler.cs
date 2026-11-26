using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Environments;

/// <summary>
/// <c>umbraco cloud environments list</c>: lists the Environments of a project, in promotion order.
/// </summary>
internal sealed class EnvironmentsListCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly IOutput _output;

    public EnvironmentsListCommandHandler(IEnvironment environment, ICloudApiClient cloudApiClient, IOutput output)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _output = output;
    }

    public async Task<int> HandleAsync(string? projectId, string? config, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(projectId, _environment, config);
        ProjectEnvironmentList list = await _cloudApiClient.ListEnvironmentsAsync(credentials, cancellationToken);
        list = list with { Environments = EnvironmentOrder.Sort(list.Environments) };

        _output.Write(list, CliJsonContext.Default.ProjectEnvironmentList, result => FormatText(result, credentials.ProjectId));
        return ExitCodes.Success;
    }

    private static string FormatText(ProjectEnvironmentList list, string projectId)
    {
        if (list.Environments.Count == 0)
        {
            return $"Umbraco Cloud project {projectId} has no environments.";
        }

        return TextTable.Format(
            ["Alias", "Name", "Type", "Can deploy", "Last CLI deployment"],
            list.Environments.Select(environment => (IReadOnlyList<string>)
            [
                TextTable.Cell(environment.Alias),
                TextTable.Cell(environment.DisplayName),
                TextTable.Cell(environment.Type),
                environment.CanTarget ? "yes" : "no",
                FormatLastDeployment(environment.LastCicdDeployment),
            ]));
    }

    private static string FormatLastDeployment(LastCicdDeployment? deployment)
        => deployment?.ArtifactId is { Length: > 0 } artifactId
            ? $"{TextTable.Cell(artifactId)} ({CloudText.FormatUtc(deployment.CompletedUtc)})"
            : TextTable.Empty;
}
