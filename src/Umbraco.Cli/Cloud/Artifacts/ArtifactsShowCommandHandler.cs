using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// <c>umbraco cloud artifacts show</c>: shows one Artifact uploaded to a project.
/// </summary>
internal sealed class ArtifactsShowCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly IOutput _output;

    public ArtifactsShowCommandHandler(IEnvironment environment, ICloudApiClient cloudApiClient, IOutput output)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _output = output;
    }

    public async Task<int> HandleAsync(ArtifactsShowCommandSettings settings, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, settings.Config);
        ArtifactResponse artifact = await _cloudApiClient.GetArtifactAsync(credentials, settings.ArtifactId, cancellationToken);

        _output.Write(artifact, CliJsonContext.Default.ArtifactResponse, ArtifactText.Details);
        return ExitCodes.Success;
    }
}
