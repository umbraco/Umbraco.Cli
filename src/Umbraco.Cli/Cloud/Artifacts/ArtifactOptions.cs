using System.CommandLine;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// The options that describe what to upload.
/// </summary>
internal sealed class ArtifactOptions
{
    public Option<string> File { get; } = new("--file", "-f") { Description = "A zip file to upload as-is." };

    public Option<string> Path { get; } = new("--path", "-p")
    {
        Description = "A directory to zip and upload: source code for a Git deployment (for example --path . in the repository root), or published output for an Artifact deployment.",
    };

    public Option<string> Type { get; } = new Option<string>("--type")
    {
        Description = "The deployment type of the directory: git (source code) or artifact (published output); detected like Umbraco Cloud does when not specified.",
    }.AcceptOnlyFromAmong("git", "artifact");

    public Option<string> Project { get; } = new("--project")
    {
        Description = "The Umbraco project to publish and upload: its project file, or a directory containing exactly one.",
    };

    public Option<string> Configuration { get; } = new("--configuration", "-c")
    {
        Description = "The build configuration to publish --project with (default: Release).",
    };

    public Option<string> Description { get; } = new("--description") { Description = "A description stored with the artifact." };

    public Option<string> Version { get; } = new("--version") { Description = "A version stored with the artifact." };

    /// <summary>
    /// Adds these options to <paramref name="command" />, which then needs exactly one source: <c>--file</c>, <c>--path</c> or <c>--project</c>.
    /// There's no default source, so a pipeline never uploads whatever directory it runs in. More than one source is a parse error; no source is
    /// reported by the command before anything else (<see cref="ArtifactsCreateCommandHandler" />), as its hint suggests the command to run from the current directory.
    /// </summary>
    public void AddTo(Command command)
    {
        command.Options.Add(File);
        command.Options.Add(Path);
        command.Options.Add(Project);
        command.Options.Add(Configuration);
        command.Options.Add(Type);
        command.Options.Add(Description);
        command.Options.Add(Version);

        const string names = "--file, --path or --project";
        command.Validators.Add(result =>
        {
            Option<string>[] given = new[] { File, Path, Project }.Where(option => result.GetValue(option) is not null).ToArray();

            // An empty value (such as an unset variable in a pipeline) would otherwise be the current directory
            foreach (Option<string> option in given.Where(option => string.IsNullOrWhiteSpace(result.GetValue(option))))
            {
                result.AddError($"{option.Name} can't be empty.");
            }

            // An empty value would otherwise publish with no configuration: an unoptimised build
            if (result.GetValue(Configuration) is { } configuration && string.IsNullOrWhiteSpace(configuration))
            {
                result.AddError("--configuration can't be empty.");
            }

            if (given.Length > 1)
            {
                result.AddError($"Specify only one of {names}.");
            }

            if (result.GetValue(Type) is not null && result.GetValue(File) is not null)
            {
                result.AddError("--type can't be used with --file.");
            }

            if (result.GetValue(Type) is not null && result.GetValue(Project) is not null)
            {
                result.AddError("--type can't be used with --project.");
            }

            // Without a source, the command suggests a --project command that keeps --configuration
            if (result.GetValue(Configuration) is not null && result.GetValue(Project) is null && given.Length > 0)
            {
                result.AddError("--configuration can only be used with --project.");
            }
        });
    }

    public ArtifactSource GetSource(ParseResult parseResult)
        => new(
            parseResult.GetValue(File),
            parseResult.GetValue(Path),
            parseResult.GetValue(Type) switch
            {
                "git" => DeploymentType.Git,
                "artifact" => DeploymentType.Artifact,
                _ => null,
            },
            parseResult.GetValue(Description),
            parseResult.GetValue(Version))
        {
            Project = parseResult.GetValue(Project),
            Configuration = parseResult.GetValue(Configuration),
        };
}
