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

        // Only shown when some Environment has a deployment slot, so a project without any (or with Git deployments) doesn't get a column of dashes
        bool showSlots = list.Environments.Any(environment => environment.DeploymentSlot is not null);
        string[] slotHeader = showSlots ? ["Slot"] : [];
        return TextTable.Format(
            ["Alias", "Name", "Type", "Can deploy", .. slotHeader, "Last CLI deployment"],
            list.Environments.Select(environment => (IReadOnlyList<string>)
            [
                TextTable.Cell(environment.Alias),
                TextTable.Cell(environment.DisplayName),
                TextTable.Cell(environment.Type),
                environment.CanTarget ? "yes" : "no",
                .. showSlots ? [FormatSlot(environment.DeploymentSlot)] : Array.Empty<string>(),
                FormatLastDeployment(environment.LastCicdDeployment),
            ]));
    }

    /// <summary>
    /// Formats what's in the deployment slot: <c>empty</c>, the state of the Deployment in it (and when it expires, once it awaits a swap),
    /// or a dash when the Environment has none (or Umbraco Cloud couldn't read it).
    /// </summary>
    private static string FormatSlot(DeploymentSlot? slot) => slot switch
    {
        null => TextTable.Empty,
        { Deployment: null } => "empty",
        { Deployment: { SwapExpiresUtc: DateTimeOffset expires } deployment } => $"{TextTable.Cell(deployment.State)} (expires {CloudText.FormatUtc(expires)})",
        { Deployment: { } deployment } => TextTable.Cell(deployment.State),
    };

    private static string FormatLastDeployment(LastCicdDeployment? deployment)
        => deployment?.ArtifactId is { Length: > 0 } artifactId
            ? $"{TextTable.Cell(artifactId)} ({CloudText.FormatUtc(deployment.CompletedUtc)})"
            : TextTable.Empty;
}
