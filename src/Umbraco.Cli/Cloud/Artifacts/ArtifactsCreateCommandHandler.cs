using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// <c>umbraco cloud artifacts create</c>: uploads an Artifact.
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
        ArtifactSource source = settings.Source.WithFullPaths(_environment.CurrentDirectory);
        if (source.Project is not null)
        {
            // Local usage errors come before the credentials, and both before anything is built
            source = source with { Project = ArtifactProject.Resolve(source.Project, _environment.CurrentDirectory) };
        }

        // The connected project is the published project's own (--project), or found from the uploaded directory (--path).
        // A zip (--file) carries no project, so it's found from the current directory
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, projectFile: source.Project, searchDirectory: source.Directory);
        ArtifactResponse artifact = await _uploader.UploadAsync(credentials, source, cancellationToken);

        _output.Write(artifact, CliJsonContext.Default.ArtifactResponse, result => ArtifactText.Uploaded(result, includeSize: true) + Environment.NewLine + ArtifactText.DeployHint(result.ArtifactId));
        return ExitCodes.Success;
    }
}
