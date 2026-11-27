namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// The files of a directory that go into an Artifact, found before they are zipped.
/// </summary>
internal sealed class ArtifactFiles
{
    public ArtifactFiles(string root, DeploymentType type, IReadOnlyList<string> files, IReadOnlyList<string> excludedFiles, long totalBytes)
    {
        Root = root;
        Type = type;
        Files = files;
        ExcludedFiles = excludedFiles;
        TotalBytes = totalBytes;
    }

    /// <summary>
    /// Gets the full path of the directory.
    /// </summary>
    public string Root { get; }

    public DeploymentType Type { get; }

    /// <summary>
    /// Gets the paths, relative to <see cref="Root" /> with forward slashes, of the files to zip.
    /// </summary>
    public IReadOnlyList<string> Files { get; }

    /// <summary>
    /// Gets the files that are left out (see <see cref="ArtifactExclusions" />).
    /// </summary>
    public IReadOnlyList<string> ExcludedFiles { get; }

    /// <summary>
    /// Gets the total size of <see cref="Files" /> before compression.
    /// </summary>
    public long TotalBytes { get; }
}
