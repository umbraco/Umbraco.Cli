namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// What to upload: an existing zip file, a directory to zip or a project to publish and zip (exactly one of <see cref="File" />, <see cref="Directory" /> and <see cref="Project" /> is set).
/// </summary>
internal sealed record ArtifactSource(string? File, string? Directory, DeploymentType? Type, string? Description, string? Version)
{
    /// <summary>
    /// Gets the full path of the <c>.csproj</c> file to publish.
    /// </summary>
    public string? Project { get; init; }

    /// <summary>
    /// Gets the build configuration to publish in (<see langword="null" /> for the default one).
    /// </summary>
    public string? Configuration { get; init; }

    /// <summary>
    /// Gets this source with <see cref="File" />, <see cref="Directory" /> and <see cref="Project" /> as full paths, a relative one taken from <paramref name="currentDirectory" />
    /// (so <c>--path .</c> is the directory the command runs in, the same one the project ID is looked up from).
    /// </summary>
    public ArtifactSource WithFullPaths(string currentDirectory)
        => this with
        {
            File = File is null ? null : Path.GetFullPath(File, currentDirectory),
            Directory = Directory is null ? null : Path.GetFullPath(Directory, currentDirectory),
            Project = Project is null ? null : Path.GetFullPath(Project, currentDirectory),
        };
}
