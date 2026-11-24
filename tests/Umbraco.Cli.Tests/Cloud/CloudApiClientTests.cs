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

    [Test]
    public async Task UploadArtifactAsync_PostsMultipartFormWithApiKeyHeader()
    {
        string zipPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.zip");
        await File.WriteAllTextAsync(zipPath, "zip-content");
        _handler.Respond(HttpStatusCode.OK, """{ "artifactId": "a-1", "fileName": "site.zip", "fileSize": 11 }""");
        var reported = new List<long>();

        try
        {
            ArtifactResponse artifact = await CreateClient().UploadArtifactAsync(Credentials, zipPath, "My site", "1.2.3", new CallbackProgress(reported.Add), CancellationToken.None);

            Assert.That(artifact.ArtifactId, Is.EqualTo("a-1"));
            RecordedRequest request = _handler.Requests.Single();
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.Uri.ToString(), Is.EqualTo("https://api.test/v2/projects/00000000-0000-0000-0000-000000000001/deployments/artifacts"));
            Assert.That(request.Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("secret-key"));
            Assert.That(request.ContentType, Is.EqualTo("multipart/form-data"));
            IReadOnlyDictionary<string, string> fields = request.FormFields();
            Assert.That(fields["file"], Is.EqualTo("zip-content"));
            Assert.That(fields["description"], Is.EqualTo("My site"));
            Assert.That(fields["version"], Is.EqualTo("1.2.3"));
            Assert.That(reported.Last(), Is.EqualTo(11));
        }
        finally
        {
            File.Delete(zipPath);
        }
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
        UsageException exception = Assert.ThrowsAsync<UsageException>(() => CreateClient().GetLatestDeploymentIdAsync(new CloudCredentials("my-project", "secret-key"), null, CancellationToken.None))!;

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

        await CreateClient().GetLatestDeploymentIdAsync(Credentials, null, CancellationToken.None);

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
        Assert.That(exception.Message, Does.Not.Contain("nope"));
    }

    [Test]
    public void GetConfigurationAsync_NoMainlineEnvironment_ThrowsCloudApiException()
    {
        _handler.Respond(HttpStatusCode.NotFound, """{ "title": "Environment was not found", "detail": "Project 00000000-0000-0000-0000-000000000001 has no mainline environment", "status": 404 }""");

        CloudApiException exception = Assert.ThrowsAsync<CloudApiException>(() => CreateClient().GetConfigurationAsync(Credentials, null, CancellationToken.None))!;

        Assert.That(exception.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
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

    private sealed class CallbackProgress : IProgress<long>
    {
        private readonly Action<long> _callback;

        public CallbackProgress(Action<long> callback) => _callback = callback;

        public void Report(long value) => _callback(value);
    }
}
