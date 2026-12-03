using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class ArtifactStorageClientTests
{
    private static readonly Uri UploadUri = new("https://storage.test/artifacts/a-1.zip?sv=2025-01-05&sp=cw&sig=s3cr3t-signature");

    private FakeHttpMessageHandler _handler = null!;
    private string _zipPath = null!;

    [SetUp]
    public void SetUp()
    {
        _handler = new FakeHttpMessageHandler();
        _zipPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.zip");
        File.WriteAllText(_zipPath, "zip-content");
    }

    [TearDown]
    public void TearDown()
    {
        _handler.Dispose();
        File.Delete(_zipPath);
    }

    [Test]
    public async Task UploadAsync_SmallArtifact_PutsOneBlockBlobWithoutTheApiKey()
    {
        _handler.Respond(HttpStatusCode.Created);
        var reported = new List<long>();

        await CreateClient().UploadAsync(UploadUri, _zipPath, new RecordingProgress(reported), CancellationToken.None);

        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Put));
        Assert.That(request.Uri.GetLeftPart(UriPartial.Path), Is.EqualTo("https://storage.test/artifacts/a-1.zip"));
        Assert.That(request.Uri.Query, Does.Contain("sig=s3cr3t-signature"));
        Assert.That(request.Headers["x-ms-blob-type"], Is.EqualTo("BlockBlob"));
        Assert.That(request.Headers["x-ms-blob-content-type"], Is.EqualTo("application/zip"));
        Assert.That(request.Headers["User-Agent"], Does.StartWith("umbraco-cli"));
        Assert.That(request.Headers.Keys, Has.None.EqualTo(CloudApiClient.ApiKeyHeaderName));
        Assert.That(request.BodyText, Is.EqualTo("zip-content"));
        Assert.That(reported.Last(), Is.EqualTo(11));
    }

    [Test]
    public async Task UploadAsync_LargerThanABlock_PutsBlocksAndCommitsTheBlockList()
    {
        for (int i = 0; i < 4; i++)
        {
            _handler.Respond(HttpStatusCode.Created);
        }

        var reported = new List<long>();

        await CreateClient(blockSize: 4).UploadAsync(UploadUri, _zipPath, new RecordingProgress(reported), CancellationToken.None);

        // "zip-content" is 11 bytes: blocks of 4, 4 and 3, then the block list that commits them
        List<RecordedRequest> blocks = _handler.Requests.Where(request => Comp(request) == "block").ToList();
        Assert.That(blocks, Has.Count.EqualTo(3));
        Assert.That(string.Concat(blocks.Select(block => block.BodyText)), Is.EqualTo("zip-content"));
        RecordedRequest blockList = _handler.Requests.Last();
        Assert.That(Comp(blockList), Is.EqualTo("blocklist"));
        Assert.That(Regex.Count(blockList.BodyText, "<Latest>"), Is.EqualTo(3));
        Assert.That(reported.Last(), Is.EqualTo(11));
    }

    [Test]
    public async Task UploadAsync_TransientFailure_IsRetried()
    {
        _handler
            .Respond(HttpStatusCode.ServiceUnavailable)
            .Respond(HttpStatusCode.Created);

        await CreateClient().UploadAsync(UploadUri, _zipPath, progress: null, CancellationToken.None);

        Assert.That(_handler.Requests, Has.Count.EqualTo(2));
        Assert.That(_handler.Requests[1].BodyText, Is.EqualTo("zip-content"));
    }

    [Test]
    public void UploadAsync_Refused_FailsWithoutShowingTheUploadUri()
    {
        _handler.Respond(HttpStatusCode.Forbidden, configure: response =>
        {
            response.Headers.Add("x-ms-error-code", "AuthenticationFailed");
            response.Content = new StringContent(
                """<?xml version="1.0" encoding="utf-8"?><Error><Code>AuthenticationFailed</Code><Message>Signed expiry time has to be after signed start time</Message></Error>""",
                Encoding.UTF8,
                "application/xml");
        });

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreateClient().UploadAsync(UploadUri, _zipPath, progress: null, CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("403").And.Contain("AuthenticationFailed"));
        Assert.That(exception.Hint, Does.Contain("expire"));
        Assert.That(exception.ToString(), Does.Not.Contain("s3cr3t-signature").And.Not.Contain("sig="));
    }

    [Test]
    public void UploadAsync_StorageUnreachable_FailsWithoutShowingTheUploadUri()
    {
        for (int i = 0; i <= ArtifactStorageClient.MaxRetries; i++)
        {
            _handler.Throw(new HttpRequestException("No such host is known. (storage.test:443)"));
        }

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreateClient().UploadAsync(UploadUri, _zipPath, progress: null, CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("No such host is known"));
        Assert.That(exception.ToString(), Does.Not.Contain("s3cr3t-signature").And.Not.Contain("sig="));
    }

    [Test]
    public void UploadAsync_RefusedOnEveryAttempt_ShowsOnlyTheStatus()
    {
        for (int i = 0; i <= ArtifactStorageClient.MaxRetries; i++)
        {
            _handler.Respond(HttpStatusCode.ServiceUnavailable, configure: response =>
            {
                response.Headers.Add("x-ms-error-code", "ServerBusy");
                response.Content = new StringContent("""<?xml version="1.0" encoding="utf-8"?><Error><Code>ServerBusy</Code><Message>Details of the request</Message></Error>""", Encoding.UTF8, "application/xml");
            });
        }

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreateClient().UploadAsync(UploadUri, _zipPath, progress: null, CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("Umbraco Cloud's storage refused the upload of the artifact (503 ServerBusy)."));
        Assert.That(exception.InnerException, Is.Null);
        Assert.That(exception.ToString(), Does.Not.Contain("Details of the request").And.Not.Contain("s3cr3t-signature"));
    }

    [Test]
    public void UploadAsync_EveryAttemptTimesOut_FailsWithoutTheSdksException()
    {
        for (int i = 0; i <= ArtifactStorageClient.MaxRetries; i++)
        {
            _handler.Hang();
        }

        CliException exception = Assert.ThrowsAsync<CliException>(
            () => CreateClient(networkTimeout: TimeSpan.FromMilliseconds(50)).UploadAsync(UploadUri, _zipPath, progress: null, CancellationToken.None))!;

        Assert.That(exception.Message, Does.StartWith("Could not upload the artifact to Umbraco Cloud's storage:"));
        Assert.That(exception.InnerException, Is.Null);
        Assert.That(_handler.Requests, Has.Count.EqualTo(ArtifactStorageClient.MaxRetries + 1));
    }

    [Test]
    public void UploadAsync_Canceled_ThrowsOperationCanceled()
    {
        _handler.Hang();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        Assert.ThrowsAsync<OperationCanceledException>(() => CreateClient().UploadAsync(UploadUri, _zipPath, progress: null, cancellation.Token));
    }

    [Test]
    public void UploadAsync_ZipCannotBeRead_FailsWithACliException()
    {
        File.Delete(_zipPath);

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreateClient().UploadAsync(UploadUri, _zipPath, progress: null, CancellationToken.None))!;

        Assert.That(exception.Message, Does.StartWith("Could not upload the artifact to Umbraco Cloud's storage:").And.Contain(Path.GetFileName(_zipPath)));
        Assert.That(_handler.Requests, Is.Empty);
    }

    private static string? Comp(RecordedRequest request) => HttpUtility.ParseQueryString(request.Uri.Query)["comp"];

    /// <summary>
    /// Creates the client with almost no delay between retries, and with one block at a time when <paramref name="blockSize" /> is set, so the blocks arrive in order.
    /// </summary>
    private ArtifactStorageClient CreateClient(int? blockSize = null, TimeSpan? networkTimeout = null) => new(new HttpClient(_handler, disposeHandler: false))
    {
        RetryDelay = TimeSpan.FromMilliseconds(1),
        NetworkTimeout = networkTimeout ?? TimeSpan.FromMinutes(10),
        BlockSize = blockSize ?? ArtifactStorageClient.DefaultBlockSize,
        MaxConcurrency = blockSize is null ? ArtifactStorageClient.DefaultMaxConcurrency : 1,
    };

    /// <summary>
    /// Records every report synchronously (<see cref="Progress{T}" /> posts them, so they could arrive after the upload is done).
    /// </summary>
    private sealed class RecordingProgress(List<long> reported) : IProgress<long>
    {
        public void Report(long value)
        {
            lock (reported)
            {
                reported.Add(value);
            }
        }
    }
}
