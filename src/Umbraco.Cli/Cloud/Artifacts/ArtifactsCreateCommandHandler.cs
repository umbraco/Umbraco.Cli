using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Projects;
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
        if (settings.Source is { File: null, Directory: null, Project: null })
        {
            // Before anything else, like the parse errors: there's no default source, so a pipeline never uploads whatever directory it runs in
            throw new UsageException(
                "Specify what to upload: --project to publish and upload an Umbraco project, --path for a directory, or --file for a zip file.",
                SuggestSource(settings.CommandLine, _environment.CurrentDirectory));
        }

        ArtifactSource source = settings.Source.WithFullPaths(_environment.CurrentDirectory);
        if (source.Project is not null)
        {
            // Local usage errors come before the credentials, and both before anything is built
            source = source with { Project = ArtifactProject.Resolve(source.Project, _environment.CurrentDirectory) };
        }

        if (source.Directory is not null)
        {
            // Before its connected project is looked for, so a mistyped --path is a usage error
            ArtifactZipBuilder.ThrowIfMissing(source.Directory);
        }

        // The connected project is the published project's own (--project), or found from the uploaded directory (--path) when it's outside the current directory
        // (so --path ../siteA uses site A's). A directory inside it (--path publish, also without a repository) and a zip (--file), which carries no project,
        // use the current directory's
        string? searchDirectory = source.Directory is not null && WebProjectLocator.IsInside(source.Directory, _environment.CurrentDirectory) is false ? source.Directory : null;
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, projectFile: source.Project, searchDirectory: searchDirectory);
        UploadedArtifact uploaded = await _uploader.UploadAsync(credentials, source, cancellationToken);

        // Every upload ends with the command to deploy it, whatever the source, with the options its deployment type needs
        _output.Write(
            uploaded.Response,
            CliJsonContext.Default.ArtifactResponse,
            result => ArtifactText.Uploaded(result, includeSize: true) + Environment.NewLine + ArtifactText.DeployHint(result.ArtifactId, uploaded.SkipPreserveUmbracoCloudJson));
        return ExitCodes.Success;
    }

    /// <summary>
    /// The hint for a missing source: when the current directory has exactly one project file, the command to run, ready to copy, with the options already given.
    /// That's <c>--project</c>, or <c>--path</c> with the directory of the <c>.umbraco</c> file for a Git deployment, which Umbraco Cloud builds from source code.
    /// The command is only suggested: it's never run without a source.
    /// </summary>
    private static string SuggestSource(IReadOnlyList<string> commandLine, string currentDirectory)
    {
        string[] projectFiles = Directory.Exists(currentDirectory) ? Directory.GetFiles(currentDirectory, "*.csproj") : [];
        if (projectFiles.Length != 1)
        {
            return "Run 'umbraco cloud artifacts create --help' for details.";
        }

        string projectFile = Path.GetFileName(projectFiles[0]);
        if (WebProjectLocator.FindDotUmbraco(currentDirectory) is string dotUmbraco)
        {
            string sourceCode = Path.GetRelativePath(currentDirectory, Path.GetDirectoryName(dotUmbraco)!);
            return $"{projectFile} deploys its source code (it has a .umbraco file). To upload the source code, run:{Environment.NewLine}"
                + $"  umbraco {Join(Without(commandLine, "--configuration", "-c"))} --path {Quote(sourceCode, always: true)}";
        }

        return $"To publish and upload {projectFile}, run:{Environment.NewLine}"
            + $"  umbraco {Join(Without(commandLine, "--type"))} --project {Quote(projectFile, always: true)}";
    }

    /// <summary>
    /// Leaves out an option (by any of its names) and its value: one that can't be combined with the suggested source.
    /// </summary>
    private static List<string> Without(IReadOnlyList<string> commandLine, params string[] names)
    {
        var kept = new List<string>();
        for (int i = 0; i < commandLine.Count; i++)
        {
            if (names.Contains(commandLine[i], StringComparer.Ordinal))
            {
                i++;
                continue;
            }

            kept.Add(commandLine[i]);
        }

        return kept;
    }

    private static string Join(IEnumerable<string> tokens) => string.Join(' ', tokens.Select(token => Quote(token, always: false)));

    /// <summary>
    /// Quotes a token that the shell would otherwise split or interpret, such as a value with a space.
    /// </summary>
    private static string Quote(string token, bool always)
        => always || token.Length == 0 || token.Any(character => char.IsLetterOrDigit(character) is false && "-_./\\:=@+,".Contains(character) is false)
            ? $"\"{token.Replace("\"", "\\\"", StringComparison.Ordinal)}\""
            : token;
}
