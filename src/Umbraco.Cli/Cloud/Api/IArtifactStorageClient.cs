namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// Uploads the content of an Artifact straight to Umbraco Cloud's storage (Azure Blob Storage), to the upload URL from the CI/CD API.
/// </summary>
internal interface IArtifactStorageClient
{
    /// <summary>
    /// Uploads a zip file to <paramref name="uploadUri" /> as a block blob, streamed from disk in blocks, reporting the bytes uploaded to <paramref name="progress" />.
    /// Each request to storage is retried on transient failures. The URL carries its own credential, so it's never shown, and the CI/CD API key is never sent.
    /// </summary>
    Task UploadAsync(Uri uploadUri, string zipPath, IProgress<long>? progress, CancellationToken cancellationToken);
}
