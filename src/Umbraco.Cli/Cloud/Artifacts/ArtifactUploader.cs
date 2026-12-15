using System.Security.Cryptography;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// Prepares (zips, or publishes and zips) and uploads an Artifact, used by <c>umbraco cloud artifacts create</c> only.
/// </summary>
internal sealed class ArtifactUploader
{
    /// <summary>
    /// The maximum size of an Artifact (2 GiB), as the v3 upload URL endpoint documents it in the CI/CD API's OpenAPI document (<c>maxUploadBytes</c>),
    /// set by <c>DefaultMaxArtifactUploadBytes</c> in the Update service of Umbraco.Cloud.Deployment. Umbraco Cloud returns the current limit with each
    /// upload URL, and the upload is checked against it too; this one lets a folder that is too large fail while it's being zipped.
    /// </summary>
    public const long DefaultMaxArtifactSize = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// The hint for an Artifact that is too large.
    /// </summary>
    public const string TooLargeHint = "Check that the artifact only holds what to deploy: folders such as node_modules, media or build output often make it too large.";

    private readonly ICloudApiClient _cloudApiClient;
    private readonly IArtifactStorageClient _storageClient;
    private readonly ArtifactPublisher _publisher;
    private readonly ArtifactZipBuilder _zipBuilder;
    private readonly IReporter _reporter;
    private readonly TimeProvider _timeProvider;

    public ArtifactUploader(ICloudApiClient cloudApiClient, IArtifactStorageClient storageClient, ArtifactPublisher publisher, ArtifactZipBuilder zipBuilder, IReporter reporter, TimeProvider timeProvider)
    {
        _cloudApiClient = cloudApiClient;
        _storageClient = storageClient;
        _publisher = publisher;
        _zipBuilder = zipBuilder;
        _reporter = reporter;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Gets the maximum size of an Artifact (settable for tests).
    /// </summary>
    internal long MaxArtifactSize { get; init; } = DefaultMaxArtifactSize;

    /// <summary>
    /// Creates (when needed), checks and uploads an Artifact. A Git deployment without a <c>.umbraco</c> file only gets a warning, and needs
    /// <c>--skip-preserve-umbraco-cloud-json</c> to be deployed.
    /// </summary>
    public async Task<UploadedArtifact> UploadAsync(CloudCredentials credentials, ArtifactSource source, CancellationToken cancellationToken)
    {
        using ArtifactPackage package = await PrepareAsync(source, cancellationToken);
        bool skipPreserveUmbracoCloudJson = package.Type == DeploymentType.Git && package.HasDotUmbraco is false;
        if (skipPreserveUmbracoCloudJson)
        {
            const string message = "The source code has no .umbraco file at its root, which Umbraco Cloud needs to preserve umbraco-cloud.json in a Git deployment.";
            const string hint = "Add the .umbraco file from your Umbraco Cloud repository, or deploy it with umbraco cloud deployments create --skip-preserve-umbraco-cloud-json.";
            _reporter.Warning(message, hint);
        }

        long length = package.Length;
        ThrowIfTooLarge(length, MaxArtifactSize);

        // Hashed before the upload URL is requested, so it takes no time from the window the URL is valid for
        string contentMd5 = await ComputeMd5Async(package.ZipPath, cancellationToken);

        // The content goes straight to storage (CI/CD API v3): the API gives the URL to upload it to, and completes the upload once Umbraco Cloud has checked it
        ArtifactUploadTarget target = await _cloudApiClient.CreateArtifactUploadAsync(credentials, source.Description, source.Version, cancellationToken);
        if (target.MaxUploadBytes is long maxUploadBytes)
        {
            ThrowIfTooLarge(length, maxUploadBytes);
        }

        string description = source.File is not null ? Path.GetFileName(source.File) : "artifact";
        try
        {
            await _reporter.TrackUploadAsync(
                $"Uploading {description}",
                length,
                async progress =>
                {
                    await _storageClient.UploadAsync(target.UploadUri, package.ZipPath, progress, cancellationToken);
                    return true;
                });
        }
        catch (CliException exception) when (target.HasExpired(_timeProvider.GetUtcNow()))
        {
            // Storage refuses an expired upload URL (403), and an upload that has run that long fails anyway: it can no longer be completed
            throw new CliException(target.FormatExpired(exception.Message.TrimEnd('.')), hint: ArtifactUploadTarget.ExpiredHint, innerException: exception);
        }

        // Umbraco Cloud reads the whole artifact back to check it, which takes a while for a large one
        _reporter.Info("Umbraco Cloud is checking the uploaded artifact.");
        return new UploadedArtifact(await _cloudApiClient.CompleteArtifactUploadAsync(credentials, target, contentMd5, cancellationToken), skipPreserveUmbracoCloudJson);
    }

    private static void ThrowIfTooLarge(long length, long maxLength)
    {
        if (length > maxLength)
        {
            throw new UsageException($"The artifact is {ByteSize.Format(length)}, but Umbraco Cloud accepts at most {ByteSize.Format(maxLength)}.", TooLargeHint);
        }
    }

    /// <summary>
    /// Gets the base64 MD5 hash of a file, which Umbraco Cloud checks the uploaded content against (it's a checksum, not a security measure).
    /// </summary>
    private static async Task<string> ComputeMd5Async(string path, CancellationToken cancellationToken)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, useAsync: true);
        return Convert.ToBase64String(await MD5.HashDataAsync(file, cancellationToken));
    }

    private async Task<ArtifactPackage> PrepareAsync(ArtifactSource source, CancellationToken cancellationToken)
    {
        if (source.File is not null)
        {
            if (File.Exists(source.File) is false)
            {
                throw new UsageException($"The file '{source.File}' does not exist.");
            }

            if (string.Equals(Path.GetExtension(source.File), ".zip", StringComparison.OrdinalIgnoreCase) is false)
            {
                throw new UsageException($"The file '{source.File}' must be a .zip file.");
            }

            return new ArtifactPackage(Path.GetFullPath(source.File), type: null, hasDotUmbraco: true, isTemporary: false);
        }

        if (source.Project is not null)
        {
            return await PublishAndZipAsync(source, cancellationToken);
        }

        return await ZipDirectoryAsync(source.Directory!, source.Type, cancellationToken);
    }

    /// <summary>
    /// Publishes the project to a temporary folder and zips the result as an Artifact, then removes the folder (also when publishing or zipping fails or is cancelled).
    /// </summary>
    private async Task<ArtifactPackage> PublishAndZipAsync(ArtifactSource source, CancellationToken cancellationToken)
    {
        string root = Path.Combine(Path.GetTempPath(), $"umbraco-cli-{Guid.NewGuid():N}");
        try
        {
            string output = Path.Combine(root, "publish");
            await _publisher.PublishAsync(source.Project!, source.Configuration, output, cancellationToken);
            return await ZipDirectoryAsync(output, DeploymentType.Artifact, cancellationToken);
        }
        finally
        {
            DeleteTemporaryFolder(root);
        }
    }

    private void DeleteTemporaryFolder(string root)
    {
        try
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Published files can be read-only (on Windows, that stops them being deleted), so clear that and try once more
                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }

                Directory.Delete(root, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _reporter.Warning($"Couldn't remove the temporary folder '{root}': {exception.Message}");
        }
    }

    private async Task<ArtifactPackage> ZipDirectoryAsync(string directory, DeploymentType? type, CancellationToken cancellationToken)
    {
        // Finding the files can take a while in a large directory, and zipping them longer, so both are reported before they run
        _reporter.Info($"Finding the files to deploy in '{directory}'.");
        ArtifactFiles files = await _zipBuilder.ListAsync(directory, type, cancellationToken);
        string kind = files.Type == DeploymentType.Git ? "a Git deployment (source code)" : "an Artifact deployment (published output)";
        string count = files.Files.Count == 1 ? "1 file" : $"{files.Files.Count} files";
        _reporter.Info($"Zipping '{directory}' for {kind}: {count}, {ByteSize.Format(files.TotalBytes)}.");
        if (files.ExcludedFiles.Count > 0)
        {
            const int listed = 5;
            string more = files.ExcludedFiles.Count > listed ? $" and {files.ExcludedFiles.Count - listed} more" : string.Empty;
            _reporter.Info($"Left out files that are never deployed (environment files, local databases, logs and temporary files): {string.Join(", ", files.ExcludedFiles.Take(listed))}{more}.");
        }

        ArtifactPackage package = await _reporter.TrackProgressAsync("Zipping", files.TotalBytes, progress => _zipBuilder.ZipAsync(files, MaxArtifactSize, progress, cancellationToken));
        _reporter.Info($"Zipped to {ByteSize.Format(package.Length)}.");
        return package;
    }
}
