namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// The files of a directory that go into an Artifact, found before they are zipped.
/// </summary>
internal sealed class ArtifactFiles
{
    public ArtifactFiles(string root, DeploymentType type, IReadOnlyList<ArtifactFile> files, IReadOnlyList<string> excludedFiles)
    {
        Root = root;
        Type = type;
        Files = files;
        ExcludedFiles = excludedFiles;
        TotalBytes = files.Sum(file => file.Length);
    }

    /// <summary>
    /// Gets the full path of the directory.
    /// </summary>
    public string Root { get; }

    public DeploymentType Type { get; }

    /// <summary>
    /// Gets the files to zip.
    /// </summary>
    public IReadOnlyList<ArtifactFile> Files { get; }

    /// <summary>
    /// Gets the files that are left out (see <see cref="ArtifactExclusions" />).
    /// </summary>
    public IReadOnlyList<string> ExcludedFiles { get; }

    /// <summary>
    /// Gets the total size of <see cref="Files" /> before compression, as they were when listed.
    /// </summary>
    public long TotalBytes { get; }
}

/// <summary>
/// A file to zip: its path relative to <see cref="ArtifactFiles.Root" /> with forward slashes, and its size when it was listed.
/// </summary>
internal sealed record ArtifactFile(string Path, long Length);
