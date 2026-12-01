using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud.Api;

/// <inheritdoc />
/// <remarks>
/// Uses the Azure Storage SDK (see ADR 0013) through the <see cref="HttpClient" /> from <c>IHttpClientFactory</c>: it uploads a zip larger than one block
/// as blocks of <see cref="BlockSize" /> (Put Block), several at a time, then commits them (Put Block List), and retries each request on its own,
/// so a dropped connection costs one block rather than the whole upload. Memory use stays at about <see cref="BlockSize" /> times <see cref="MaxConcurrency" />.
/// </remarks>
internal sealed class ArtifactStorageClient : IArtifactStorageClient
{
    public const int DefaultBlockSize = 8 * 1024 * 1024;

    public const int DefaultMaxConcurrency = 4;

    /// <summary>
    /// The number of times a request to storage is retried after a transient failure.
    /// </summary>
    public const int MaxRetries = 5;

    private readonly HttpClient _httpClient;

    public ArtifactStorageClient(HttpClient httpClient) => _httpClient = httpClient;

    /// <summary>
    /// Gets the size of a block, and the largest zip uploaded in one request (settable for tests).
    /// </summary>
    internal int BlockSize { get; init; } = DefaultBlockSize;

    /// <summary>
    /// Gets the number of blocks uploaded at a time (settable for tests).
    /// </summary>
    internal int MaxConcurrency { get; init; } = DefaultMaxConcurrency;

    /// <summary>
    /// Gets the delay before the first retry, which doubles with each retry up to 30 seconds (settable for tests).
    /// </summary>
    internal TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(1);

    public async Task UploadAsync(Uri uploadUri, string zipPath, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        var options = new BlobClientOptions
        {
            Transport = new HttpClientTransport(_httpClient),
            Retry =
            {
                Mode = RetryMode.Exponential,
                MaxRetries = MaxRetries,
                Delay = RetryDelay,
                MaxDelay = TimeSpan.FromSeconds(30),
            },
        };

        // The SDK's logging is EventSource-based, which the CLI turns off (see ADR 0011); it's disabled here too, so the upload URL can't end up in a trace
        options.Diagnostics.IsLoggingEnabled = false;
        options.Diagnostics.IsDistributedTracingEnabled = false;
        options.Diagnostics.ApplicationId = "umbraco-cli";

        var blob = new BlockBlobClient(uploadUri, options);
        await using var file = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 81920, useAsync: true);
        var uploadOptions = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = "application/zip" },
            ProgressHandler = progress,
            TransferOptions = new StorageTransferOptions
            {
                InitialTransferSize = BlockSize,
                MaximumTransferSize = BlockSize,
                MaximumConcurrency = MaxConcurrency,
            },
        };

        // The SDK's exceptions aren't passed on (the CLI shows inner exceptions with --verbose), as they can carry details of the request
        try
        {
            await blob.UploadAsync(file, uploadOptions, cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status != 0)
        {
            string errorCode = string.IsNullOrEmpty(exception.ErrorCode) ? string.Empty : $" {exception.ErrorCode}";
            throw new CliException(
                $"Umbraco Cloud's storage refused the upload of the artifact ({exception.Status}{errorCode}).",
                hint: exception.Status == 403
                    ? "The upload URL is only valid for a limited time (by default 60 minutes), so it may have expired: run the command again."
                    : "Run the command again; if it keeps failing, contact Umbraco Cloud support.");
        }
        catch (Exception exception) when (exception is RequestFailedException or AggregateException && cancellationToken.IsCancellationRequested is false)
        {
            // No response (status 0), or every retry failed without one (the SDK then throws the failures of all attempts together)
            throw new CliException($"Could not upload the artifact to Umbraco Cloud's storage: {GetRootCause(exception).Message}");
        }
    }

    private static Exception GetRootCause(Exception exception)
    {
        while (true)
        {
            Exception? inner = exception is AggregateException aggregate ? aggregate.InnerExceptions.LastOrDefault() : exception.InnerException;
            if (inner is null)
            {
                return exception;
            }

            exception = inner;
        }
    }
}
