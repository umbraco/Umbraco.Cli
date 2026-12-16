using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class CloudApiClientTests
{
    private static readonly CloudCredentials Credentials = new("00000000-0000-0000-0000-000000000001", "secret-key");

    private static readonly ArtifactUploadTarget Upload = new("a-1", new Uri("https://storage.test/artifacts/a-1.zip?sig=s3cr3t-signature"), maxUploadBytes: null);

    private const string Configuration = """
        { "projectId": "00000000-0000-0000-0000-000000000001", "environmentId": "00000000-0000-0000-0000-0000000000e1", "environmentAlias": "development",
          "environmentVariables": [
            { "name": "Umbraco__Cloud__Deploy__Settings__ApiKey", "value": "s3cr3t-value" },
            { "name": "Umbraco__Licenses__Products__Umbraco.Deploy", "value": "UMBRACO-CLOUD" } ] }
        """;

    private FakeHttpMessageHandler _handler = null!;
    private FakeTimeProvider _timeProvider = null!;

    [SetUp]
    public void SetUp()
    {
        _handler = new FakeHttpMessageHandler();
        _timeProvider = new FakeTimeProvider();
    }

    [TearDown]
    public void TearDown() => _handler.Dispose();

    private const string UploadUrlResponse = """
        { "artifactId": "a-1", "uploadUri": "https://storage.test/artifacts/a-1.zip?sv=2025-01-05&sig=s3cr3t-signature", "blobType": "BlockBlob", "maxUploadBytes": 2147483648, "expiresOn": "2026-12-02T15:30:00Z" }
        """;

    [Test]
    public async Task CreateArtifactUploadAsync_PostsDescriptionAndVersionToTheUploadUrlEndpoint()
    {
        _handler.Respond(HttpStatusCode.OK, UploadUrlResponse);

        ArtifactUploadTarget target = await CreateClient().CreateArtifactUploadAsync(Credentials, "My site", "1.2.3", CancellationToken.None);

        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(request.Uri.ToString(), Is.EqualTo("https://api.test/v3/projects/00000000-0000-0000-0000-000000000001/deployments/artifacts/upload-url"));
        Assert.That(request.Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("secret-key"));
        JsonNode body = JsonNode.Parse(request.BodyText)!;
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("My site"));
        Assert.That(body["version"]!.GetValue<string>(), Is.EqualTo("1.2.3"));
        Assert.That(target.ArtifactId, Is.EqualTo("a-1"));
        Assert.That(target.UploadUri, Is.EqualTo(new Uri("https://storage.test/artifacts/a-1.zip?sv=2025-01-05&sig=s3cr3t-signature")));
        Assert.That(target.MaxUploadBytes, Is.EqualTo(2147483648));
        Assert.That(target.ExpiresOn, Is.EqualTo(new DateTimeOffset(2026, 12, 2, 15, 30, 0, TimeSpan.Zero)));
    }

    [Test]
    public async Task CreateArtifactUploadAsync_WithoutExpiresOn_HasNoExpiry()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "artifactId": "a-1", "uploadUri": "https://storage.test/artifacts/a-1.zip?sig=s" }""");

        ArtifactUploadTarget target = await CreateClient().CreateArtifactUploadAsync(Credentials, null, null, CancellationToken.None);

        Assert.That(target.ExpiresOn, Is.Null);
    }

    [Test]
    public async Task CreateArtifactUploadAsync_TargetNeverShowsTheUploadUri()
    {
        _handler.Respond(HttpStatusCode.OK, UploadUrlResponse);

        ArtifactUploadTarget target = await CreateClient().CreateArtifactUploadAsync(Credentials, null, null, CancellationToken.None);

        Assert.That(target.ToString(), Does.Not.Contain("s3cr3t-signature").And.Not.Contain("storage.test"));
    }

    [Test]
    public void CreateArtifactUploadAsync_WithoutUploadUri_Fails()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "artifactId": "a-1", "maxUploadBytes": 2147483648 }""");

        Assert.ThrowsAsync<CliException>(() => CreateClient().CreateArtifactUploadAsync(Credentials, null, null, CancellationToken.None));
    }

    [Test]
    public async Task CompleteArtifactUploadAsync_PostsTheContentMd5()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "artifactId": "a-1", "fileName": "a-1.zip", "fileSize": 11, "detectedDeploymentType": "ArtifactDeployment" }""");

        ArtifactResponse artifact = await CreateClient().CompleteArtifactUploadAsync(Credentials, Upload, "q83vEjRWeJA=", CancellationToken.None);

        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(request.Uri.ToString(), Is.EqualTo("https://api.test/v3/projects/00000000-0000-0000-0000-000000000001/deployments/artifacts/a-1/complete"));
        Assert.That(request.Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("secret-key"));
        Assert.That(JsonNode.Parse(request.BodyText)!["contentMd5"]!.GetValue<string>(), Is.EqualTo("q83vEjRWeJA="));
        Assert.That(artifact.ArtifactId, Is.EqualTo("a-1"));
        Assert.That(artifact.FileSize, Is.EqualTo(11));
    }

    [Test]
    public async Task CompleteArtifactUploadAsync_RetriesTransientFailures()
    {
        // Completing is idempotent (a completed upload is completed again with the same checksum), so a lost response can be retried
        _handler
            .Respond(HttpStatusCode.BadGateway, """{ "title": "Could not complete artifact upload" }""")
            .Throw(new HttpRequestException("Connection reset"))
            .Respond(HttpStatusCode.OK, """{ "artifactId": "a-1" }""");

        ArtifactResponse artifact = await TimeAdvancer.RunAsync(
            CreateClient().CompleteArtifactUploadAsync(Credentials, Upload, "q83vEjRWeJA=", CancellationToken.None),
            _timeProvider,
            TimeSpan.FromSeconds(1));

        Assert.That(artifact.ArtifactId, Is.EqualTo("a-1"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(3));
    }

    [Test]
    public async Task GetArtifactAsync_GetsTheArtifactWithoutItsBlobUrl()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "artifactId": "a1a1a1a1-0000-0000-0000-000000000001", "fileName": "site.zip", "blobUrl": "https://blob/a-1", "fileSize": 11, "version": "1.4.0", "detectedDeploymentType": "ArtifactDeployment" }""");

        ArtifactResponse artifact = await CreateClient().GetArtifactAsync(Credentials, "a1a1a1a1-0000-0000-0000-000000000001", CancellationToken.None);

        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(request.Uri.ToString(), Is.EqualTo("https://api.test/v2/projects/00000000-0000-0000-0000-000000000001/deployments/artifacts/a1a1a1a1-0000-0000-0000-000000000001"));
        Assert.That(request.Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("secret-key"));
        Assert.That(artifact.ArtifactId, Is.EqualTo("a1a1a1a1-0000-0000-0000-000000000001"));
        Assert.That(artifact.FileName, Is.EqualTo("site.zip"));
        Assert.That(artifact.FileSize, Is.EqualTo(11));
        Assert.That(artifact.Version, Is.EqualTo("1.4.0"));
        Assert.That(artifact.BlobUrl, Is.Null);
    }

    [Test]
    public async Task GetArtifactAsync_TrimsTheArtifactId()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "artifactId": "a1a1a1a1-0000-0000-0000-000000000001" }""");

        await CreateClient().GetArtifactAsync(Credentials, " a1a1a1a1-0000-0000-0000-000000000001 ", CancellationToken.None);

        Assert.That(_handler.Requests.Single().Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/deployments/artifacts/a1a1a1a1-0000-0000-0000-000000000001"));
    }

    // An empty value, '.' or '..' would otherwise be dropped from the URL and reach the list of artifacts or deployments
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(".")]
    [TestCase("..")]
    [TestCase("a b/c")]
    [TestCase("x?take=1")]
    public void GetArtifactAsync_InvalidArtifactId_IsAUsageErrorWithoutARequest(string artifactId)
    {
        UsageException exception = Assert.ThrowsAsync<UsageException>(() => CreateClient().GetArtifactAsync(Credentials, artifactId, CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo($"'{artifactId}' isn't a valid artifact ID: Umbraco Cloud IDs are GUIDs."));
        Assert.That(exception.Hint, Is.EqualTo("Run 'umbraco cloud artifacts list' to see the IDs of the project's artifacts."));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public void GetArtifactAsync_NotFound_NamesTheArtifactAndProjectAndPointsToTheList()
    {
        _handler.Respond(HttpStatusCode.NotFound, """{ "title": "Not Found", "detail": "Artifact 'a1a1a1a1-0000-0000-0000-000000000009' was not found." }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().GetArtifactAsync(Credentials, "a1a1a1a1-0000-0000-0000-000000000009", CancellationToken.None))!;

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(exception.ExitCode, Is.EqualTo(ExitCodes.Error));
        Assert.That(exception.Message, Is.EqualTo("No completed artifact a1a1a1a1-0000-0000-0000-000000000009 was found in Umbraco Cloud project 00000000-0000-0000-0000-000000000001 (Artifact 'a1a1a1a1-0000-0000-0000-000000000009' was not found)."));
        Assert.That(exception.Hint, Is.EqualTo("Run 'umbraco cloud artifacts list' to see the IDs of the project's artifacts. Check the project ID (--project-id or UMBRACO_CLOUD_PROJECT_ID)."));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task GetArtifactAsync_RetriesTransientFailures()
    {
        _handler
            .Respond(HttpStatusCode.BadGateway)
            .Throw(new HttpRequestException("Connection reset"))
            .Respond(HttpStatusCode.OK, """{ "artifactId": "a1a1a1a1-0000-0000-0000-000000000001" }""");

        ArtifactResponse artifact = await TimeAdvancer.RunAsync(
            CreateClient().GetArtifactAsync(Credentials, "a1a1a1a1-0000-0000-0000-000000000001", CancellationToken.None),
            _timeProvider,
            TimeSpan.FromSeconds(1));

        Assert.That(artifact.ArtifactId, Is.EqualTo("a1a1a1a1-0000-0000-0000-000000000001"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(3));
    }

    [Test]
    public void CompleteArtifactUploadAsync_Conflict_SaysToUploadAgain()
    {
        _handler.Respond(HttpStatusCode.Conflict, """{ "title": "Could not complete artifact upload", "detail": "The artifact upload 'a-1' can no longer be completed - the upload window closed." }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().CompleteArtifactUploadAsync(Credentials, Upload, "q83vEjRWeJA=", CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("can no longer be completed - the upload window closed"));
        Assert.That(exception.Hint, Does.Contain("again"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void CompleteArtifactUploadAsync_ConflictAfterARetry_SaysTheArtifactMayBeCompleted()
    {
        // The first request may still be completing the upload when the retry arrives, and moves it away, so the retry gets a 409
        _handler
            .Respond(HttpStatusCode.GatewayTimeout, """{ "title": "Gateway Timeout" }""")
            .Respond(HttpStatusCode.Conflict, """{ "title": "Could not complete artifact upload", "detail": "No uploaded artifact found at the expected location." }""");

        Task<ArtifactResponse> complete = CreateClient().CompleteArtifactUploadAsync(Credentials, Upload, "q83vEjRWeJA=", CancellationToken.None);
        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => TimeAdvancer.RunAsync(complete, _timeProvider, TimeSpan.FromSeconds(1)))!;

        Assert.That(exception.Message, Does.Contain("repeated request").And.Contain("may have completed it").And.Contain("No uploaded artifact found"));
        Assert.That(exception.Hint, Does.Contain("--artifact-id a-1"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public void CompleteArtifactUploadAsync_ConflictAfterTheUploadUrlExpired_SaysTheUploadTookTooLong()
    {
        // Umbraco Cloud refuses to complete an upload after its URL expired, with a 409
        var upload = new ArtifactUploadTarget("a-1", Upload.UploadUri, maxUploadBytes: null, expiresOn: new DateTimeOffset(2026, 12, 2, 15, 30, 0, TimeSpan.FromHours(1)));
        _timeProvider.SetUtcNow(new DateTimeOffset(2026, 12, 2, 14, 31, 0, TimeSpan.Zero));
        _handler.Respond(HttpStatusCode.Conflict, """{ "title": "Could not complete artifact upload", "detail": "The artifact upload 'a-1' can no longer be completed - the upload window closed." }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().CompleteArtifactUploadAsync(Credentials, upload, "q83vEjRWeJA=", CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("The upload URL expired at 14:30:00 UTC, before the upload of the artifact was completed (The artifact upload 'a-1' can no longer be completed - the upload window closed)."));
        Assert.That(exception.Hint, Does.Contain("Run the command again").And.Contain("faster connection"));
    }

    [Test]
    public void CompleteArtifactUploadAsync_ConflictBeforeTheUploadUrlExpired_KeepsUmbracoCloudsReason()
    {
        var upload = new ArtifactUploadTarget("a-1", Upload.UploadUri, maxUploadBytes: null, expiresOn: new DateTimeOffset(2026, 12, 2, 14, 30, 0, TimeSpan.Zero));
        _timeProvider.SetUtcNow(new DateTimeOffset(2026, 12, 2, 14, 29, 0, TimeSpan.Zero));
        _handler.Respond(HttpStatusCode.Conflict, """{ "title": "Could not complete artifact upload", "detail": "No uploaded artifact found at the expected location." }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().CompleteArtifactUploadAsync(Credentials, upload, "q83vEjRWeJA=", CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("No uploaded artifact found at the expected location."));
        Assert.That(exception.Hint, Is.EqualTo("Run the command again to upload the artifact again."));
    }

    [Test]
    public void CompleteArtifactUploadAsync_ContentMismatch_SaysTheUploadedContentDiffersAndToUploadAgain()
    {
        _handler.Respond(HttpStatusCode.UnprocessableEntity, """{ "title": "The uploaded artifact was refused", "detail": "The uploaded content does not match the contentMd5.", "reason": "ContentMismatch" }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().CompleteArtifactUploadAsync(Credentials, Upload, "q83vEjRWeJA=", CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("The artifact Umbraco Cloud received doesn't match the file that was uploaded (The uploaded content does not match the contentMd5)."));
        Assert.That(exception.Hint, Does.Contain("Run the command again").And.Contain("nothing changes the file"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void CompleteArtifactUploadAsync_DeploymentTypeMismatch_SaysToDeployThePublishedOutput()
    {
        _handler.Respond(HttpStatusCode.UnprocessableEntity, """{ "title": "The uploaded artifact was refused", "detail": "The archive has no Umbraco.Core.dll at its root.", "reason": "DeploymentTypeMismatch" }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().CompleteArtifactUploadAsync(Credentials, Upload, "q83vEjRWeJA=", CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("Umbraco Cloud refused the artifact, as it isn't the kind of deployment the project takes (The archive has no Umbraco.Core.dll at its root)."));
        Assert.That(exception.Hint, Does.Contain("artifacts create --project").And.Contain("Umbraco.Core.dll"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [TestCase("")]
    [TestCase(""", "reason": "SomethingNew" """)]
    public void CompleteArtifactUploadAsync_RefusedWithoutAKnownReason_ShowsWhyAndSaysToUploadAgain(string reason)
    {
        // A refusal Umbraco Cloud doesn't classify, or a reason added after this CLI, is handled by uploading again under a new upload URL
        _handler.Respond(HttpStatusCode.UnprocessableEntity, $$"""{ "title": "The uploaded artifact was refused", "detail": "The artifact could not be read"{{reason}} }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().CompleteArtifactUploadAsync(Credentials, Upload, "q83vEjRWeJA=", CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("Umbraco Cloud refused the uploaded artifact (The artifact could not be read)."));
        Assert.That(exception.Hint, Is.EqualTo("Run the command again to upload the artifact again."));
    }

    [Test]
    public async Task StartDeploymentAsync_PostsCamelCaseBody()
    {
        _handler.Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Pending" }""");

        DeploymentResponse deployment = await CreateClient().StartDeploymentAsync(
            Credentials,
            new StartDeploymentRequest { ArtifactId = "a-1", TargetEnvironmentAlias = "stage", CommitMessage = "Ship it", SkipVersionCheck = true },
            CancellationToken.None);

        Assert.That(deployment.DeploymentId, Is.EqualTo("d0000000-0000-0000-0000-000000000001"));
        JsonNode body = JsonNode.Parse(_handler.Requests.Single().BodyText)!;
        Assert.That(body["artifactId"]!.GetValue<string>(), Is.EqualTo("a-1"));
        Assert.That(body["targetEnvironmentAlias"]!.GetValue<string>(), Is.EqualTo("stage"));
        Assert.That(body["commitMessage"]!.GetValue<string>(), Is.EqualTo("Ship it"));
        Assert.That(body["skipVersionCheck"]!.GetValue<bool>(), Is.True);
        Assert.That(body["noBuildAndRestore"]!.GetValue<bool>(), Is.False);
        Assert.That(body["skipPreserveUmbracoCloudJson"]!.GetValue<bool>(), Is.False);
        Assert.That(body["runSchemaExtraction"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task StartDeploymentAsync_ToTheSlot_SendsDeployToSlotAndTheMaxWait()
    {
        _handler
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Pending" }""")
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000002", "deploymentState": "Pending" }""");
        CloudApiClient client = CreateClient();

        await client.StartDeploymentAsync(
            Credentials,
            new StartDeploymentRequest { ArtifactId = "a-1", TargetEnvironmentAlias = "live", CommitMessage = "m", DeployToSlot = true, MaxSlotSwapWaitTimeMinutes = 90 },
            CancellationToken.None);
        await client.StartDeploymentAsync(
            Credentials,
            new StartDeploymentRequest { ArtifactId = "a-1", TargetEnvironmentAlias = "live", CommitMessage = "m" },
            CancellationToken.None);

        JsonNode slot = JsonNode.Parse(_handler.Requests[0].BodyText)!;
        Assert.That(slot["deployToSlot"]!.GetValue<bool>(), Is.True);
        Assert.That(slot["maxSlotSwapWaitTimeMinutes"]!.GetValue<int>(), Is.EqualTo(90));
        JsonNode production = JsonNode.Parse(_handler.Requests[1].BodyText)!;
        Assert.That(production["deployToSlot"]!.GetValue<bool>(), Is.False);
        Assert.That(production["maxSlotSwapWaitTimeMinutes"], Is.Null);
    }

    [Test]
    public void StartDeploymentAsync_Conflict_ExplainsAnotherDeploymentIsRunning()
    {
        _handler.Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "A deployment is already running." }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().StartDeploymentAsync(
            Credentials,
            new StartDeploymentRequest { ArtifactId = "a", TargetEnvironmentAlias = "dev", CommitMessage = "m" },
            CancellationToken.None))!;

        Assert.That(exception.ExitCode, Is.EqualTo(ExitCodes.Error));
        Assert.That(exception.Message, Does.Contain("another deployment is in progress").And.Contain("A deployment is already running"));
    }

    [Test]
    public void StartDeploymentAsync_Timeout_IsAnErrorThatMayHaveStartedTheDeployment()
    {
        _handler.Hang();

        CliException exception = Assert.ThrowsAsync<CliException>(() => new CloudApiClient(CreateHttpClient(), _timeProvider, Mock.Of<IReporter>()) { RequestTimeout = TimeSpan.FromMilliseconds(50) }.StartDeploymentAsync(
            Credentials,
            new StartDeploymentRequest { ArtifactId = "a", TargetEnvironmentAlias = "dev", CommitMessage = "m" },
            CancellationToken.None))!;

        Assert.That(exception, Is.Not.InstanceOf<OperationCanceledException>());
        Assert.That(exception.ExitCode, Is.EqualTo(ExitCodes.Error));
        Assert.That(exception.Message, Does.Contain("may have started"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task GetDeploymentAsync_ClampsLongRetryAfter()
    {
        _handler
            .Respond(HttpStatusCode.TooManyRequests, configure: response => response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromHours(1)))
            .Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Completed" }""");

        DeploymentResponse deployment = await TimeAdvancer.RunAsync(
            CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None),
            _timeProvider,
            TimeSpan.FromSeconds(1),
            maxSteps: 70);

        Assert.That(deployment.IsCompleted, Is.True);
    }

    [Test]
    public void Unauthorized_MapsToAuthenticationExitCode()
    {
        _handler.Respond(HttpStatusCode.Unauthorized);

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None))!;

        Assert.That(exception.ExitCode, Is.EqualTo(ExitCodes.AuthenticationFailed));
        Assert.That(exception.Hint, Does.Contain("UMBRACO_CLOUD_API_KEY"));
    }

    [Test]
    public void BadRequest_IncludesProblemDetail()
    {
        _handler.Respond(HttpStatusCode.BadRequest, """{ "title": "Bad Request", "detail": "Invalid target environment." }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("Umbraco Cloud responded 400 Bad Request (Invalid target environment)."));
    }

    [Test]
    public async Task GetDeploymentAsync_PassesLastModifiedUtc()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "InProgress" }""");

        await CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero), CancellationToken.None);

        Assert.That(_handler.Requests.Single().Uri.Query, Is.EqualTo("?lastModifiedUtc=2026-09-30T12%3A00%3A00.0000000%2B00%3A00"));
    }

    [Test]
    public async Task GetDeploymentAsync_RetriesTransientFailuresWithBackoff()
    {
        _handler
            .Respond(HttpStatusCode.ServiceUnavailable)
            .Throw(new HttpRequestException("Connection reset"))
            .Respond(HttpStatusCode.TooManyRequests, configure: response => response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(3)))
            .Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Completed" }""");

        DeploymentResponse deployment = await TimeAdvancer.RunAsync(
            CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None),
            _timeProvider,
            TimeSpan.FromSeconds(1));

        Assert.That(deployment.IsCompleted, Is.True);
        Assert.That(_handler.Requests, Has.Count.EqualTo(4));
    }

    [Test]
    public void GetDeploymentAsync_GivesUpAfterMaxAttempts()
    {
        for (int i = 0; i < CloudApiClient.MaxPollAttempts; i++)
        {
            _handler.Respond(HttpStatusCode.BadGateway);
        }

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => TimeAdvancer.RunAsync(
            CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None),
            _timeProvider,
            TimeSpan.FromSeconds(5)))!;

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
        Assert.That(_handler.Requests, Has.Count.EqualTo(CloudApiClient.MaxPollAttempts));
    }

    [Test]
    public async Task GetDeploymentAsync_MissingFields_KeepDefaults()
    {
        _handler.Respond(HttpStatusCode.OK, "{}");

        DeploymentResponse deployment = await CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None);

        Assert.That(deployment.DeploymentStatusMessages, Is.Empty);
        Assert.That(deployment.DeploymentState, Is.Empty);
        Assert.That(deployment.DeploymentId, Is.Empty);
    }

    [Test]
    public async Task GetDeploymentAsync_MapsTheGeneratedModel()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "deploymentId": "d0000000-0000-0000-0000-000000000001",
              "projectId": "00000000-0000-0000-0000-000000000001",
              "environmentAlias": "live",
              "deploymentState": "InProgress",
              "deploymentStatusMessages": [ { "message": "Building", "timestampUtc": "2026-09-30T12:00:00Z" } ],
              "createdUtc": "2026-09-30T11:59:00Z",
              "modifiedUtc": "2026-09-30T12:00:00Z",
              "cloudRepositoryUpdated": true
            }
            """);

        DeploymentResponse deployment = await CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None);

        Assert.That(deployment.DeploymentId, Is.EqualTo("d0000000-0000-0000-0000-000000000001"));
        Assert.That(deployment.ProjectId, Is.EqualTo("00000000-0000-0000-0000-000000000001"));
        Assert.That(deployment.EnvironmentAlias, Is.EqualTo("live"));
        Assert.That(deployment.DeploymentState, Is.EqualTo("InProgress"));
        Assert.That(deployment.DeploymentStatusMessages.Single().Message, Is.EqualTo("Building"));
        Assert.That(deployment.DeploymentStatusMessages.Single().TimestampUtc, Is.EqualTo(new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero)));
        Assert.That(deployment.CreatedUtc, Is.EqualTo(new DateTimeOffset(2026, 9, 30, 11, 59, 0, TimeSpan.Zero)));
        Assert.That(deployment.CompletedUtc, Is.Null);
        Assert.That(deployment.CloudRepositoryUpdated, Is.True);
    }

    [Test]
    public async Task GetDeploymentAsync_UnknownState_IsEmptySoTheWaitContinues()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "SomethingNew" }""");

        DeploymentResponse deployment = await CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None);

        Assert.That(deployment.DeploymentState, Is.Empty);
        Assert.That(deployment.IsTerminal, Is.False);
    }

    [Test]
    public void InvalidProjectId_IsAUsageErrorWithoutSendingTheKey()
    {
        UsageException exception = Assert.ThrowsAsync<UsageException>(() => CreateClient().GetLatestDeploymentIdAsync(new CloudCredentials("my-project", "secret-key"), null, includeActive: false, CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("'my-project' isn't a valid project ID"));
        Assert.That(exception.Hint, Does.Contain("CI/CD Flow"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public void InvalidDeploymentId_IsAUsageErrorWithoutSendingTheKey()
    {
        UsageException exception = Assert.ThrowsAsync<UsageException>(() => CreateClient().GetDeploymentAsync(Credentials, "latest", null, CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("'latest' isn't a valid deployment ID"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task GetDeploymentAsync_NullsAndUnknownProperties_AreIgnored()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "deploymentId": "d0000000-0000-0000-0000-000000000001",
              "deploymentState": "Queued",
              "deploymentStatusMessages": null,
              "completedUtc": null,
              "cloudRepositoryUpdated": null,
              "addedLater": { "values": [ 1, 2 ] }
            }
            """);

        DeploymentResponse deployment = await CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None);

        Assert.That(deployment.DeploymentState, Is.EqualTo("Queued"));
        Assert.That(deployment.DeploymentStatusMessages, Is.Empty);
        Assert.That(deployment.CompletedUtc, Is.Null);
        // Unknown, not "no changes"
        Assert.That(deployment.CloudRepositoryUpdated, Is.Null);
    }

    [Test]
    public async Task GetDeploymentAsync_MapsTheSlotFields()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "deploymentId": "d0000000-0000-0000-0000-000000000001",
              "deploymentState": "Failed",
              "artifactId": "a-1",
              "commitMessage": "Add the header",
              "slotUrl": "https://slot.example",
              "swapExpiresUtc": "2026-11-20T14:00:00Z",
              "swapRequested": true,
              "failureReason": "SwapRolledBack"
            }
            """);

        DeploymentResponse deployment = await CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None);

        Assert.That(deployment.ArtifactId, Is.EqualTo("a-1"));
        Assert.That(deployment.CommitMessage, Is.EqualTo("Add the header"));
        Assert.That(deployment.SlotUrl, Is.EqualTo("https://slot.example"));
        Assert.That(deployment.SwapExpiresUtc, Is.EqualTo(new DateTimeOffset(2026, 11, 20, 14, 0, 0, TimeSpan.Zero)));
        Assert.That(deployment.SwapRequested, Is.True);
        Assert.That(deployment.FailureReason, Is.EqualTo(SlotFailureReasons.SwapRolledBack));
    }

    [Test]
    public async Task GetDeploymentAsync_UnknownFailureReason_IsNull()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Failed", "failureReason": "AddedLater" }""");

        DeploymentResponse deployment = await CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None);

        Assert.That(deployment.FailureReason, Is.Null);
        Assert.That(deployment.IsFailed, Is.True);
    }

    [Test]
    public async Task GetLatestDeploymentIdAsync_IncludeActive_AsksTheApiForActiveDeployments()
    {
        _handler
            .Respond(HttpStatusCode.OK, """{ "data": [{ "id": "d0000000-0000-0000-0000-000000000009" }] }""")
            .Respond(HttpStatusCode.OK, """{ "data": [] }""");
        CloudApiClient client = CreateClient();

        string? active = await client.GetLatestDeploymentIdAsync(Credentials, "live", includeActive: true, CancellationToken.None);
        await client.GetLatestDeploymentIdAsync(Credentials, "live", includeActive: false, CancellationToken.None);

        Assert.That(active, Is.EqualTo("d0000000-0000-0000-0000-000000000009"));
        Assert.That(_handler.Requests[0].Uri.Query, Does.Contain("includeActive=true"));
        Assert.That(_handler.Requests[1].Uri.Query, Does.Not.Contain("includeActive"));
    }

    [Test]
    public async Task SwapDeploymentAsync_PostsTheEnvironmentAndGuard()
    {
        _handler.Respond(HttpStatusCode.Accepted, """{ "deploymentId": "d0000000-0000-0000-0000-00000000000a", "deploymentState": "AwaitingSwap", "swapRequested": true }""");

        DeploymentResponse deployment = await CreateClient().SwapDeploymentAsync(
            Credentials,
            new SlotDecisionRequest { TargetEnvironmentAlias = "live", DeploymentId = "D0000000-0000-0000-0000-00000000000A" },
            CancellationToken.None);

        Assert.That(deployment.SwapRequested, Is.True);
        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(request.Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/deployments/swap"));
        JsonNode body = JsonNode.Parse(request.BodyText)!;
        Assert.That(body["targetEnvironmentAlias"]!.GetValue<string>(), Is.EqualTo("live"));
        Assert.That(body["deploymentId"]!.GetValue<string>(), Is.EqualTo("d0000000-0000-0000-0000-00000000000a"));
    }

    [Test]
    public async Task RejectDeploymentAsync_PostsTheEnvironmentOnly()
    {
        _handler.Respond(HttpStatusCode.Accepted, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "AwaitingSwap" }""");

        await CreateClient().RejectDeploymentAsync(Credentials, new SlotDecisionRequest { TargetEnvironmentAlias = "live" }, CancellationToken.None);

        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/deployments/reject"));
        JsonNode body = JsonNode.Parse(request.BodyText)!;
        Assert.That(body["targetEnvironmentAlias"]!.GetValue<string>(), Is.EqualTo("live"));
        Assert.That(body["deploymentId"], Is.Null);
    }

    [Test]
    public void SwapDeploymentAsync_Conflict_ThrowsWithTheApiDetail()
    {
        _handler.Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().SwapDeploymentAsync(
            Credentials,
            new SlotDecisionRequest { TargetEnvironmentAlias = "live" },
            CancellationToken.None))!;

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(exception.ExitCode, Is.EqualTo(ExitCodes.Error));
        Assert.That(exception.Message, Does.Contain("No deployment awaits a swap on live"));
    }

    [TestCase("""{ "title": "Conflict", "detail": "" }""", "Conflict.")]
    [TestCase("""{ "title": "Conflict", "detail": "  " }""", "Conflict.")]
    [TestCase("""{ "title": "", "detail": "" }""", "Umbraco Cloud refused the swap (409 Conflict).")]
    public void SwapDeploymentAsync_ConflictWithoutDetail_FallsBackToTheTitle(string problem, string message)
    {
        _handler.Respond(HttpStatusCode.Conflict, problem);

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().SwapDeploymentAsync(
            Credentials,
            new SlotDecisionRequest { TargetEnvironmentAlias = "live" },
            CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo(message));
    }

    [Test]
    public void ListDeploymentsAsync_Timeout_IsAnError()
    {
        _handler.Hang();

        CliException exception = Assert.ThrowsAsync<CliException>(() => new CloudApiClient(CreateHttpClient(), _timeProvider, Mock.Of<IReporter>()) { RequestTimeout = TimeSpan.FromMilliseconds(50) }
            .ListDeploymentsAsync(Credentials, skip: 0, take: 1, "live", includeActive: true, CancellationToken.None))!;

        Assert.That(exception.ExitCode, Is.EqualTo(ExitCodes.Error));
        Assert.That(exception.Message, Does.Contain("didn't respond within"));
    }

    [Test]
    public void SwapDeploymentAsync_ServerError_IsNotRetried()
    {
        _handler.Respond(HttpStatusCode.ServiceUnavailable).Respond(HttpStatusCode.Accepted, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001" }""");

        Assert.ThrowsAsync<CloudApiException>(() => CreateClient().SwapDeploymentAsync(Credentials, new SlotDecisionRequest { TargetEnvironmentAlias = "live" }, CancellationToken.None));

        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void RejectDeploymentAsync_Timeout_MayHaveBeenAccepted()
    {
        _handler.Hang();

        CliException exception = Assert.ThrowsAsync<CliException>(() => new CloudApiClient(CreateHttpClient(), _timeProvider, Mock.Of<IReporter>()) { RequestTimeout = TimeSpan.FromMilliseconds(50) }.RejectDeploymentAsync(
            Credentials,
            new SlotDecisionRequest { TargetEnvironmentAlias = "live" },
            CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("to the reject; it may have been accepted anyway"));
        Assert.That(exception.Hint, Does.Contain("umbraco cloud deployments status -e live"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public void SwapDeploymentAsync_DeploymentIdNotAGuid_IsAUsageError()
    {
        Assert.ThrowsAsync<UsageException>(() => CreateClient().SwapDeploymentAsync(
            Credentials,
            new SlotDecisionRequest { TargetEnvironmentAlias = "live", DeploymentId = "latest" },
            CancellationToken.None));

        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task GetDeploymentAsync_ReadsStatesCaseInsensitively()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "inProgress" }""");

        DeploymentResponse deployment = await CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None);

        Assert.That(deployment.DeploymentState, Is.EqualTo("InProgress"));
    }

    [Test]
    public async Task GetDeploymentAsync_WritesIdsInLowerCase()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "D0000000-0000-0000-0000-00000000000A", "projectId": "00000000-0000-0000-0000-00000000000B" }""");

        DeploymentResponse deployment = await CreateClient().GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-00000000000a", null, CancellationToken.None);

        Assert.That(deployment.DeploymentId, Is.EqualTo("d0000000-0000-0000-0000-00000000000a"));
        Assert.That(deployment.ProjectId, Is.EqualTo("00000000-0000-0000-0000-00000000000b"));
    }

    [Test]
    public async Task Requests_SendTheApiKeyAndAcceptJson()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "data": [] }""");

        await CreateClient().GetLatestDeploymentIdAsync(Credentials, null, includeActive: false, CancellationToken.None);

        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("secret-key"));
        Assert.That(request.Headers["Accept"], Is.EqualTo("application/json"));
    }

    [Test]
    public async Task BaseAddressWithAPath_KeepsThePath()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001" }""");
        var client = new CloudApiClient(
            new HttpClient(_handler, disposeHandler: false) { BaseAddress = CloudApiClient.GetBaseAddress("https://api.test/cloud", "VARIABLE") },
            _timeProvider,
            Mock.Of<IReporter>());

        await client.GetDeploymentAsync(Credentials, "d0000000-0000-0000-0000-000000000001", null, CancellationToken.None);

        Assert.That(
            _handler.Requests.Single().Uri.ToString(),
            Is.EqualTo("https://api.test/cloud/v2/projects/00000000-0000-0000-0000-000000000001/deployments/d0000000-0000-0000-0000-000000000001"));
    }

    [Test]
    public async Task ListEnvironmentsAsync_MapsTheEnvironments()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "projectId": "00000000-0000-0000-0000-000000000001",
              "deploymentType": "ArtifactDeployment",
              "environments": [
                { "id": "E0000000-0000-0000-0000-000000000001", "alias": "dev", "displayName": "Development", "type": "Mainline", "nextEnvironmentId": "E0000000-0000-0000-0000-000000000002", "canTarget": true, "lastCicdDeployment": null },
                { "id": "e0000000-0000-0000-0000-000000000003", "alias": "flex1", "displayName": "Feature", "type": "Flexible", "nextEnvironmentId": null, "canTarget": true,
                  "lastCicdDeployment": { "deploymentId": "d0000000-0000-0000-0000-000000000001", "artifactId": "a-1", "completedUtc": "2026-11-20T10:00:00Z" } },
                { "type": "Mainline" }
              ]
            }
            """);

        ProjectEnvironmentList list = await CreateClient().ListEnvironmentsAsync(Credentials, CancellationToken.None);

        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/environments"));
        Assert.That(request.Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("secret-key"));
        Assert.That(list.ProjectId, Is.EqualTo("00000000-0000-0000-0000-000000000001"));
        Assert.That(list.Environments.Select(environment => environment.Alias), Is.EqualTo(new[] { "dev", "flex1", string.Empty }));

        ProjectEnvironment dev = list.Environments[0];
        Assert.That(dev.Id, Is.EqualTo("e0000000-0000-0000-0000-000000000001"));
        Assert.That(dev.DisplayName, Is.EqualTo("Development"));
        Assert.That(dev.Type, Is.EqualTo(EnvironmentTypes.Mainline));
        Assert.That(dev.NextEnvironmentId, Is.EqualTo("e0000000-0000-0000-0000-000000000002"));
        Assert.That(dev.CanTarget, Is.True);
        Assert.That(dev.LastCicdDeployment, Is.Null);

        ProjectEnvironment flex = list.Environments[1];
        Assert.That(flex.Type, Is.EqualTo(EnvironmentTypes.Flexible));
        Assert.That(flex.NextEnvironmentId, Is.Null);
        Assert.That(flex.LastCicdDeployment!.ArtifactId, Is.EqualTo("a-1"));
        Assert.That(flex.LastCicdDeployment.DeploymentId, Is.EqualTo("d0000000-0000-0000-0000-000000000001"));
        Assert.That(flex.LastCicdDeployment.CompletedUtc, Is.EqualTo(new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero)));

        Assert.That(list.Environments[2].CanTarget, Is.False);
        Assert.That(list.Environments.Select(environment => environment.DeploymentSlot), Is.All.Null);
    }

    [TestCase("ArtifactDeployment", DeploymentTypes.Artifact)]
    [TestCase("GitDeployment", DeploymentTypes.Git)]
    public async Task ListEnvironmentsAsync_MapsDeploymentType(string deploymentType, string expected)
    {
        _handler.Respond(HttpStatusCode.OK, $$"""{ "deploymentType": "{{deploymentType}}", "environments": [] }""");

        ProjectEnvironmentList list = await CreateClient().ListEnvironmentsAsync(Credentials, CancellationToken.None);

        Assert.That(list.DeploymentType, Is.EqualTo(expected));
    }

    [Test]
    public async Task ListEnvironmentsAsync_NoDeploymentType_IsNull()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "environments": [] }""");

        ProjectEnvironmentList list = await CreateClient().ListEnvironmentsAsync(Credentials, CancellationToken.None);

        Assert.That(list.DeploymentType, Is.Null);
    }

    [Test]
    public async Task ListEnvironmentsAsync_MapsTheDeploymentSlot()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "environments": [
                { "alias": "live", "type": "Mainline", "canTarget": true,
                  "deploymentSlot": { "slotName": "warmup", "previewUrl": "https://live-warmup.example.com",
                    "deployment": { "deploymentId": "d0000000-0000-0000-0000-000000000001", "artifactId": "a-1", "state": "AwaitingSwap",
                      "createdUtc": "2026-11-26T10:00:00Z", "swapExpiresUtc": "2026-11-26T12:00:00Z" } } },
                { "alias": "dev", "type": "Mainline", "canTarget": true, "deploymentSlot": { "slotName": "warmup", "previewUrl": null, "deployment": null } }
              ]
            }
            """);

        ProjectEnvironmentList list = await CreateClient().ListEnvironmentsAsync(Credentials, CancellationToken.None);

        DeploymentSlot live = list.Environments[0].DeploymentSlot!;
        Assert.That(live.SlotName, Is.EqualTo("warmup"));
        Assert.That(live.PreviewUrl, Is.EqualTo("https://live-warmup.example.com"));
        Assert.That(live.Deployment!.DeploymentId, Is.EqualTo("d0000000-0000-0000-0000-000000000001"));
        Assert.That(live.Deployment.ArtifactId, Is.EqualTo("a-1"));
        Assert.That(live.Deployment.State, Is.EqualTo("AwaitingSwap"));
        Assert.That(live.Deployment.CreatedUtc, Is.EqualTo(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.Zero)));
        Assert.That(live.Deployment.SwapExpiresUtc, Is.EqualTo(new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero)));

        DeploymentSlot dev = list.Environments[1].DeploymentSlot!;
        Assert.That(dev.Deployment, Is.Null);
        Assert.That(dev.PreviewUrl, Is.Null);
    }

    [TestCase("""{ "projectId": "00000000-0000-0000-0000-000000000001", "deploymentType": "GitDeployment", "environments": [] }""", "GitDeployment")]
    [TestCase("""{ "deploymentType": "ArtifactDeployment", "environments": [] }""", "ArtifactDeployment")]
    [TestCase("""{ "deploymentType": "SomethingNew", "environments": [] }""", null)]
    [TestCase("""{ "environments": [] }""", null)]
    public async Task GetDeploymentTypeAsync_GetsTheEnvironmentsWithApiKeyHeader(string json, string? expected)
    {
        _handler.Respond(HttpStatusCode.OK, json);

        string? deploymentType = await CreateClient().GetDeploymentTypeAsync(Credentials, CancellationToken.None);

        Assert.That(deploymentType, Is.EqualTo(expected));
        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(request.Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/environments"));
        Assert.That(request.Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("secret-key"));
    }

    [Test]
    public async Task GetConfigurationAsync_WithoutAnEnvironment_GetsTheDefault()
    {
        _handler.Respond(HttpStatusCode.OK, Configuration);

        ProjectConfiguration configuration = await CreateClient().GetConfigurationAsync(Credentials, null, CancellationToken.None);

        Assert.That(configuration.EnvironmentAlias, Is.EqualTo("development"));
        Assert.That(configuration.Variables, Is.EquivalentTo(new Dictionary<string, string>
        {
            ["Umbraco__Cloud__Deploy__Settings__ApiKey"] = "s3cr3t-value",
            ["Umbraco__Licenses__Products__Umbraco.Deploy"] = "UMBRACO-CLOUD",
        }));
        RecordedRequest request = _handler.Requests.Single();
        Assert.That(request.Method, Is.EqualTo(HttpMethod.Get));
        Assert.That(request.Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/configuration"));
        Assert.That(request.Uri.Query, Is.Empty);
        Assert.That(request.Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("secret-key"));
    }

    [Test]
    public async Task GetConfigurationAsync_WithAnEnvironment_SendsTheAlias()
    {
        _handler.Respond(HttpStatusCode.OK, Configuration);

        await CreateClient().GetConfigurationAsync(Credentials, "flex-1", CancellationToken.None);

        Assert.That(_handler.Requests.Single().Uri.Query, Is.EqualTo("?environmentAlias=flex-1"));
    }

    [Test]
    public void GetConfigurationAsync_UnknownEnvironment_ThrowsUsageError()
    {
        _handler.Respond(HttpStatusCode.NotFound, """{ "title": "Environment was not found", "detail": "Project 00000000-0000-0000-0000-000000000001 has no environment with alias nope", "status": 404 }""");

        UsageException exception = Assert.ThrowsAsync<UsageException>(() => CreateClient().GetConfigurationAsync(Credentials, "nope", CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("Umbraco Cloud project 00000000-0000-0000-0000-000000000001 has no environment 'nope'."));
        Assert.That(exception.Hint, Does.Contain("Umbraco Cloud Portal"));
    }

    [Test]
    public void GetConfigurationAsync_ProjectNotFound_IsNotReportedAsAnUnknownEnvironment()
    {
        _handler.Respond(HttpStatusCode.NotFound, """{ "title": "Project was not found", "detail": "Could not find project 00000000-0000-0000-0000-000000000001", "status": 404 }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().GetConfigurationAsync(Credentials, "nope", CancellationToken.None))!;

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(exception.Message, Does.Not.Contain("nope").And.Contain("Could not find project"));
        Assert.That(exception.Hint, Does.Contain("Check the project ID"));
    }

    [Test]
    public void GetConfigurationAsync_NoMainlineEnvironment_ThrowsCloudApiException()
    {
        _handler.Respond(HttpStatusCode.NotFound, """{ "title": "Environment was not found", "detail": "Project 00000000-0000-0000-0000-000000000001 has no mainline environment", "status": 404 }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().GetConfigurationAsync(Credentials, null, CancellationToken.None))!;

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(exception.Message, Does.Contain("has no mainline environment"));
        Assert.That(exception.Hint, Does.Contain("--environment"));
    }

    [Test]
    public void GetConfigurationAsync_VariableWithoutAName_Throws()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "environmentAlias": "development", "environmentVariables": [ { "name": "", "value": "s3cr3t-value" } ] }""");

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreateClient().GetConfigurationAsync(Credentials, null, CancellationToken.None))!;

        Assert.That(exception.Message, Does.Not.Contain("s3cr3t"));
    }

    [TestCase(1, 5)]
    [TestCase(2, 10)]
    [TestCase(3, 20)]
    [TestCase(4, 25)]
    [TestCase(9, 25)]
    public void GetBackoff_DoublesUpToThePollInterval(int attempt, int expectedSeconds)
        => Assert.That(CloudApiClient.GetBackoff(attempt), Is.EqualTo(TimeSpan.FromSeconds(expectedSeconds)));

    [TestCase(null, "https://api.cloud.umbraco.com/")]
    [TestCase("", "https://api.cloud.umbraco.com/")]
    [TestCase("https://api.example.com", "https://api.example.com/")]
    [TestCase("http://localhost:5000/", "http://localhost:5000/")]
    public void GetBaseAddress_AcceptsHttpsAndLocalHttp(string? url, string expected)
        => Assert.That(CloudApiClient.GetBaseAddress(url, "VARIABLE").ToString(), Is.EqualTo(expected));

    [TestCase("http://api.example.com")]
    [TestCase("ftp://api.example.com")]
    [TestCase("not a url")]
    public void GetBaseAddress_RefusesUrlsThatWouldExposeTheApiKey(string url)
        => Assert.That(() => CloudApiClient.GetBaseAddress(url, "VARIABLE"), Throws.TypeOf<UsageException>().With.Message.Contains("VARIABLE"));

    private CloudApiClient CreateClient() => new(CreateHttpClient(), _timeProvider, Mock.Of<IReporter>());

    private HttpClient CreateHttpClient() => new(_handler, disposeHandler: false) { BaseAddress = new Uri("https://api.test/") };
}
