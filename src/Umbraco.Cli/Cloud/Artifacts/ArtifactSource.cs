namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// What to upload: an existing zip file or a directory to zip (exactly one of <see cref="File" /> and <see cref="Directory" /> is set).
/// </summary>
internal sealed record ArtifactSource(string? File, string? Directory, DeploymentType? Type, string? Description, string? Version)
{
    /// <summary>
    /// Gets this source with <see cref="File" /> and <see cref="Directory" /> as full paths, a relative one taken from <paramref name="currentDirectory" />
    /// (so <c>--path .</c> is the directory the command runs in, the same one the project ID is looked up from).
    /// </summary>
    public ArtifactSource WithFullPaths(string currentDirectory)
        => this with
        {
            File = File is null ? null : Path.GetFullPath(File, currentDirectory),
            Directory = Directory is null ? null : Path.GetFullPath(Directory, currentDirectory),
        };
}
