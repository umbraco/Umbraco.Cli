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

        // Only shown when some Environment has a deployment slot, so a project without any (or with Git deployments) doesn't get a column of dashes.
        // It follows the latest deployment, so the Artifact production got and the one awaiting the swap read side by side
        bool showSlots = list.Environments.Any(environment => environment.DeploymentSlot is not null);
        string[] slotHeader = showSlots ? ["Slot"] : [];
        return TextTable.Format(
            ["Alias", "Name", "Type", "Can deploy", "Last CLI deployment", .. slotHeader],
            list.Environments.Select(environment =>
            {
                string[] slotCell = showSlots ? [FormatSlot(environment.DeploymentSlot)] : [];
                return (IReadOnlyList<string>)
                [
                    TextTable.Cell(environment.Alias),
                    TextTable.Cell(environment.DisplayName),
                    TextTable.Cell(environment.Type),
                    environment.CanTarget ? "yes" : "no",
                    FormatLastDeployment(environment.LastCicdDeployment),
                    .. slotCell,
                ];
            }));
    }

    /// <summary>
    /// Formats what's in the deployment slot: <c>empty</c>, or the Artifact of the Deployment in it with its state (and when it expires, once it awaits a swap);
    /// a dash when the Environment has none (or Umbraco Cloud couldn't read it).
    /// </summary>
    private static string FormatSlot(DeploymentSlot? slot)
    {
        if (slot is null)
        {
            return TextTable.Empty;
        }

        if (slot.Deployment is not { } deployment)
        {
            return "empty";
        }

        string state = deployment.SwapExpiresUtc is DateTimeOffset expires
            ? $"{TextTable.Cell(deployment.State)}, expires {CloudText.FormatUtc(expires)}"
            : TextTable.Cell(deployment.State);
        return deployment.ArtifactId is { Length: > 0 } artifactId ? $"{TextTable.Cell(artifactId)} ({state})" : state;
    }

    private static string FormatLastDeployment(LastCicdDeployment? deployment)
        => deployment?.ArtifactId is { Length: > 0 } artifactId
            ? $"{TextTable.Cell(artifactId)} ({CloudText.FormatUtc(deployment.CompletedUtc)})"
            : TextTable.Empty;
}
