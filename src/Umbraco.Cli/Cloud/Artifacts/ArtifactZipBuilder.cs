using System.IO.Compression;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// Creates the zip file to upload from a directory.
/// </summary>
internal sealed class ArtifactZipBuilder
{
    public const string DotUmbracoFileName = ".umbraco";

    private readonly IGit _git;

    public ArtifactZipBuilder(IGit git) => _git = git;

    /// <summary>
    /// Gets the directory the temporary zip files are written to (settable for tests).
    /// </summary>
    internal string TemporaryDirectory { get; init; } = Path.GetTempPath();

    /// <summary>
    /// Throws a <see cref="UsageException" /> when <paramref name="directory" /> doesn't exist.
    /// </summary>
    public static void ThrowIfMissing(string directory)
    {
        if (Directory.Exists(Path.GetFullPath(directory)) is false)
        {
            throw new UsageException($"The directory '{directory}' does not exist.");
        }
    }

    /// <summary>
    /// Finds the files of a directory to zip: all files for an Artifact deployment, or the files git would commit (never <c>.git</c>, always <c>.gitignore</c>)
    /// for a Git deployment, leaving out the <see cref="ArtifactExclusions" />. When <c>type</c> is <c>null</c>, it is detected like Umbraco Cloud does.
    /// </summary>
    public async Task<ArtifactFiles> ListAsync(string directory, DeploymentType? type, CancellationToken cancellationToken)
    {
        ThrowIfMissing(directory);
        string root = Path.GetFullPath(directory);

        IReadOnlyList<string> allFiles = EnumerateFiles(root);
        DeploymentType resolvedType = type ?? ArtifactClassifier.Classify(allFiles) ?? throw new UsageException(
            $"Could not detect the deployment type of '{directory}': it contains neither Umbraco.Core.dll at its root (published output) nor a project or solution file (source code).",
            "Use --type git or --type artifact.");

        IReadOnlyList<string> candidates = resolvedType == DeploymentType.Git ? await GetGitFilesAsync(root, cancellationToken) : allFiles;
        List<string> excluded = candidates.Where(ArtifactExclusions.IsExcluded).ToList();
        List<ArtifactFile> files = candidates
            .Where(file => ArtifactExclusions.IsExcluded(file) is false)
            .Select(file => new ArtifactFile(file, new FileInfo(Path.Combine(root, file)).Length))
            .ToList();

        return new ArtifactFiles(root, resolvedType, files, excluded);
    }

    /// <summary>
    /// Zips the files to a temporary zip file, reporting the bytes of the files zipped so far to <paramref name="progress" />. The sizes are the ones
    /// from listing, so the progress ends at exactly <see cref="ArtifactFiles.TotalBytes" />.
    /// </summary>
    /// <exception cref="UsageException">The zip grew larger than <paramref name="maxLength" />: zipping stops there, and the zip is deleted.</exception>
    public async Task<ArtifactPackage> ZipAsync(ArtifactFiles files, long maxLength, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        string zipPath = Path.Combine(TemporaryDirectory, $"umbraco-cli-{Guid.NewGuid():N}.zip");
        try
        {
            // Compressing is CPU-bound, so it runs off the caller's thread to keep the progress display and cancellation responsive
            await Task.Run(
                () =>
                {
                    using FileStream stream = File.Create(zipPath);
                    using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
                    long zippedBytes = 0;
                    for (int index = 0; index < files.Files.Count; index++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        ArtifactFile file = files.Files[index];
                        zip.CreateEntryFromFile(Path.Combine(files.Root, file.Path), file.Path, CompressionLevel.Optimal);
                        zippedBytes += file.Length;
                        progress?.Report(zippedBytes);

                        // The sum of the file sizes can't be checked up front, as compressing can make the zip much smaller, so the zip is checked as it grows
                        // (each entry is written out before the next is added; the central directory at the end adds a little more)
                        if (stream.Length > maxLength)
                        {
                            throw new UsageException(
                                $"The artifact grew too large while zipping, after {index + 1} of {files.Files.Count} files: Umbraco Cloud accepts at most {ByteSize.Format(maxLength)}.",
                                ArtifactUploader.TooLargeHint);
                        }
                    }
                },
                cancellationToken);
        }
        catch
        {
            File.Delete(zipPath);
            throw;
        }

        bool hasDotUmbraco = files.Files.Any(file => string.Equals(file.Path, DotUmbracoFileName, StringComparison.Ordinal));
        return new ArtifactPackage(zipPath, files.Type, hasDotUmbraco, isTemporary: true);
    }

    private static List<string> EnumerateFiles(string root)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };

        return Directory.EnumerateFiles(root, "*", options)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(path => IsInGitDirectory(path) is false)
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsRegularFile(string path)
    {
        var file = new FileInfo(path);
        return file.Exists && file.LinkTarget is null;
    }

    private static bool IsInGitDirectory(string relativePath)
        => relativePath.StartsWith(".git/", StringComparison.Ordinal) || relativePath.Contains("/.git/", StringComparison.Ordinal);

    private async Task<IReadOnlyList<string>> GetGitFilesAsync(string root, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> listed = await _git.ListFilesAsync(root, cancellationToken);

        // Files deleted from the work tree are still listed while they're in the index, and symbolic links are skipped
        // (like in an Artifact deployment), so a link can't add content from outside the directory
        var files = listed
            .Where(path => IsInGitDirectory(path) is false && path != ".git")
            .Where(path => IsRegularFile(Path.Combine(root, path)))
            .ToList();

        // Umbraco Cloud stages the zip honouring its own .gitignore, so it must always be included
        if (files.Contains(".gitignore", StringComparer.Ordinal) is false && File.Exists(Path.Combine(root, ".gitignore")))
        {
            files.Add(".gitignore");
        }

        return files;
    }
}
