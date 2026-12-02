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
        Description = "A directory to zip and upload: source code for a Git deployment, published output for an Artifact deployment (default: the repository, when it has a .umbraco file).",
    };

    public Option<string> Type { get; } = new Option<string>("--type")
    {
        Description = "The deployment type of the directory: git (source code) or artifact (published output); detected like Umbraco Cloud does when not specified.",
    }.AcceptOnlyFromAmong("git", "artifact");

    public Option<string> Description { get; } = new("--description") { Description = "A description stored with the artifact." };

    public Option<string> Version { get; } = new("--version") { Description = "A version stored with the artifact." };

    public void AddTo(Command command)
    {
        command.Options.Add(File);
        command.Options.Add(Path);
        command.Options.Add(Type);
        command.Options.Add(Description);
        command.Options.Add(Version);

        command.Validators.Add(result =>
        {
            if (result.GetValue(Type) is not null && result.GetValue(File) is not null)
            {
                result.AddError("--type can't be used with --file.");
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
            parseResult.GetValue(Version));
}
