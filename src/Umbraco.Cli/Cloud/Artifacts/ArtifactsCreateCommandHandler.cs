using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Artifacts;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// <c>umbraco cloud deployments upload</c>: uploads an Artifact.
/// </summary>
internal sealed class ArtifactsCreateCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ArtifactUploader _uploader;
    private readonly IOutput _output;

    public ArtifactsCreateCommandHandler(IEnvironment environment, ArtifactUploader uploader, IOutput output)
    {
        _environment = environment;
        _uploader = uploader;
        _output = output;
    }

    public async Task<int> HandleAsync(ArtifactsCreateCommandSettings settings, CancellationToken cancellationToken)
    {
        ArtifactSource source = settings.Source.WithDefault(_environment.CurrentDirectory);
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, settings.Config, source.Directory);
        ArtifactResponse artifact = await _uploader.UploadAsync(credentials, source, requireDotUmbraco: false, cancellationToken);

        _output.Write(artifact, CliJsonContext.Default.ArtifactResponse, result => ArtifactText.Uploaded(result, includeSize: true));
        return ExitCodes.Success;
    }
}
