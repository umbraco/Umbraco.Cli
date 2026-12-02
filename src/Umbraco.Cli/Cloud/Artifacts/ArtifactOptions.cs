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

    public Option<string> Description { get; } = new("--description") { Description = "A description stored with the artifact." };

    public Option<string> Version { get; } = new("--version") { Description = "A version stored with the artifact." };

    /// <summary>
    /// Adds these options to <paramref name="command" />, which then needs exactly one source: <c>--file</c>, <c>--path</c>
    /// or, when <paramref name="artifactId" /> is given, that option. There's no default source, so a pipeline never uploads whatever directory it runs in.
    /// </summary>
    public void AddTo(Command command, Option<string>? artifactId = null)
    {
        command.Options.Add(File);
        command.Options.Add(Path);
        command.Options.Add(Type);
        command.Options.Add(Description);
        command.Options.Add(Version);

        string names = artifactId is null ? "--file or --path" : "--artifact-id, --file or --path";
        command.Validators.Add(result =>
        {
            Option<string>[] given = new[] { artifactId, File, Path }.OfType<Option<string>>().Where(option => result.GetValue(option) is not null).ToArray();

            // An empty value (such as an unset variable in a pipeline) would otherwise be the current directory
            foreach (Option<string> option in given.Where(option => string.IsNullOrWhiteSpace(result.GetValue(option))))
            {
                result.AddError($"{option.Name} can't be empty.");
            }

            int sources = given.Length;
            if (sources == 0)
            {
                result.AddError($"Specify one of {names}.");
            }
            else if (sources > 1)
            {
                result.AddError($"Specify only one of {names}.");
            }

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
