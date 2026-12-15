using System.Net;
using Moq;
using Moq.Language;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class CloudConnectorTests
{
    private const string ProjectId = "00000000-0000-0000-0000-0000000000ab";

    private const string OtherProjectId = "00000000-0000-0000-0000-0000000000cd";

    private FakeEnvironment _environment = null!;
    private Mock<ICloudApiClient> _cloudApi = null!;
    private Mock<IPrompter> _prompter = null!;
    private Mock<IReporter> _reporter = null!;
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
        _environment = new FakeEnvironment(_root) { DataDirectory = Path.Combine(_root, "data") };
        _cloudApi = new Mock<ICloudApiClient>(MockBehavior.Strict);
        _prompter = new Mock<IPrompter>(MockBehavior.Strict);
        _reporter = new Mock<IReporter>();
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, recursive: true);

    [Test]
    public async Task NonInteractive_UsesOptionThenVariable_NoRequest()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = OtherProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = " key-1 ";

        CloudConnection? fromOption = await Connector().ConnectAsync(ProjectId, interactive: false, CancellationToken.None);
        CloudConnection? fromVariable = await Connector().ConnectAsync(null, interactive: false, CancellationToken.None);

        Assert.That(fromOption, Is.EqualTo(new CloudConnection(ProjectId, "key-1", SaveApiKey: false)));
        Assert.That(fromVariable, Is.EqualTo(new CloudConnection(OtherProjectId, "key-1", SaveApiKey: false)));
        Assert.That(_cloudApi.Invocations, Is.Empty);
    }

    [Test]
    public async Task NonInteractive_NoProjectId_ReturnsNull()
    {
        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: false, CancellationToken.None);

        Assert.That(connection, Is.Null);
        Assert.That(_cloudApi.Invocations, Is.Empty);
    }

    [Test]
    public async Task NonInteractive_InvalidVariable_WarnsAndReturnsNull()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "not-a-guid";

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: false, CancellationToken.None);

        Assert.That(connection, Is.Null);
        Assert.That(Warnings().Single(), Does.StartWith($"{CloudCredentialsResolver.ProjectIdVariable}: ").And.Contain("The UserSecretsId wasn't set and the configuration wasn't pulled."));
    }

    [Test]
    public async Task Interactive_AsksIdAndKey_ChecksAndSavesTypedKey()
    {
        SetUpAnswers(id: ProjectId, key: "key-1");
        SetUpCheck(ProjectId, "key-1");

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.EqualTo(new CloudConnection(ProjectId, "key-1", SaveApiKey: true)));
        _cloudApi.Verify(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Interactive_EmptyProjectId_ReturnsNullWithoutAskingTheKey()
    {
        SetUpAnswers(id: string.Empty);

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.Null);
        _prompter.Verify(p => p.AskOptionalSecretAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(_cloudApi.Invocations, Is.Empty);
    }

    [Test]
    public async Task Interactive_ProjectIdIsNormalised()
    {
        SetUpAnswers(id: "  00000000-0000-0000-0000-0000000000AB ", key: "key-1");
        SetUpCheck(ProjectId, "key-1");

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection!.ProjectId, Is.EqualTo("00000000-0000-0000-0000-0000000000ab"));
    }

    [Test]
    public async Task Interactive_InvalidProjectId_IsAskedAgain()
    {
        _prompter.SetupSequence(p => p.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>()))
            .ReturnsAsync("nope")
            .ReturnsAsync(ProjectId);
        _prompter.Setup(p => p.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("key-1");
        SetUpCheck(ProjectId, "key-1");

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection!.ProjectId, Is.EqualTo(ProjectId));
        Assert.That(Warnings(), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Interactive_SavedKey_IsUsedWithoutAsking()
    {
        SaveKey(ProjectId, "saved-key");
        SetUpCheck(ProjectId, "saved-key");

        CloudConnection? connection = await Connector().ConnectAsync(ProjectId, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.EqualTo(new CloudConnection(ProjectId, "saved-key", SaveApiKey: true)));
        _prompter.Verify(p => p.AskOptionalSecretAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Interactive_EnvKeyAndSavedKey_EnvWinsAndFileUnchanged()
    {
        SaveKey(ProjectId, "saved-key");
        string file = new CloudCredentialsStore(_environment.DataDirectory).PathFor(ProjectId);
        byte[] before = File.ReadAllBytes(file);
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "env-key";
        SetUpCheck(ProjectId, "env-key");

        CloudConnection? connection = await Connector().ConnectAsync(ProjectId, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.EqualTo(new CloudConnection(ProjectId, "env-key", SaveApiKey: false)));
        Assert.That(File.ReadAllBytes(file), Is.EqualTo(before));
    }

    [Test]
    public async Task Interactive_RejectedKey_IsAskedAgainThenAccepted()
    {
        _prompter.Setup(p => p.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.Setup(p => p.AskAsync(CloudConnector.ProjectIdRetryQuestion, ProjectId, It.IsAny<CancellationToken>())).ReturnsAsync(OtherProjectId);
        _prompter.SetupSequence(p => p.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>()))
            .ReturnsAsync("wrong")
            .ReturnsAsync("right");
        _cloudApi.Setup(api => api.GetLatestDeploymentIdAsync(It.Is<CloudCredentials>(c => c.ApiKey == "wrong"), null, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CloudApiException(HttpStatusCode.Unauthorized, "Rejected."));
        SetUpCheck(OtherProjectId, "right");

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.EqualTo(new CloudConnection(OtherProjectId, "right", SaveApiKey: true)));
        Assert.That(Warnings(), Has.Some.Contain("wasn't accepted"));
    }

    [Test]
    public async Task Interactive_RejectedThreeTimes_ReturnsNull()
    {
        _prompter.Setup(p => p.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.Setup(p => p.AskAsync(CloudConnector.ProjectIdRetryQuestion, ProjectId, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.SetupSequence(p => p.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>()))
            .ReturnsAsync("typed-key-1")
            .ReturnsAsync("typed-key-2")
            .ReturnsAsync("typed-key-3");
        _cloudApi.Setup(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CloudApiException(HttpStatusCode.Forbidden, "Rejected."));

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.Null);
        _cloudApi.Verify(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()), Times.Exactly(CloudConnector.MaxChecks));
        string output = string.Join('\n', _reporter.Invocations.SelectMany(i => i.Arguments).Select(a => a?.ToString()));
        Assert.That(output, Does.Not.Contain("typed-key"));
    }

    [Test]
    public async Task Interactive_RejectedEnvKey_ReturnsNullWithoutAsking()
    {
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "env-key";
        _cloudApi.Setup(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CloudApiException(HttpStatusCode.Unauthorized, "Rejected."));

        CloudConnection? connection = await Connector().ConnectAsync(ProjectId, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.Null);
        Assert.That(Warnings(), Has.Some.Contain("wasn't accepted"));
        _cloudApi.Verify(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Interactive_NetworkFailure_NotTriedAgain_WarnsAndReturnsNull()
    {
        SetUpAnswers(id: ProjectId, key: "key-1");
        _prompter.Setup(p => p.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _cloudApi.Setup(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("No route to host."));

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.Null);
        Assert.That(Warnings().Single(), Does.Contain("No route to host."));
    }

    [Test]
    public async Task Interactive_NetworkFailure_TriedAgain_ChecksTheSameIdAndKeyWithoutUsingUpTheChecks()
    {
        SetUpAnswers(id: ProjectId, key: "key-1");
        _prompter.Setup(p => p.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        ISetupSequentialResult<Task<string?>> checks = _cloudApi.SetupSequence(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()));
        for (int i = 0; i < CloudConnector.MaxChecks; i++)
        {
            checks = checks.ThrowsAsync(new HttpRequestException("No route to host."));
        }

        checks.ReturnsAsync("deployment-1");

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.EqualTo(new CloudConnection(ProjectId, "key-1", SaveApiKey: true)));
        _prompter.Verify(p => p.AskOptionalSecretAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _prompter.Verify(p => p.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>()), Times.Exactly(CloudConnector.MaxChecks));
    }

    [Test]
    public void Interactive_Cancelled_Propagates()
    {
        SetUpAnswers(id: ProjectId, key: "key-1");
        _cloudApi.Setup(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAsync<OperationCanceledException>(async () => await Connector().ConnectAsync(null, interactive: true, cancellation.Token));
    }

    [Test]
    public async Task Interactive_IdFromOption_IsNotAskedAgainAfterARejection()
    {
        _prompter.SetupSequence(p => p.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>()))
            .ReturnsAsync("wrong")
            .ReturnsAsync("right");
        _cloudApi.Setup(api => api.GetLatestDeploymentIdAsync(It.Is<CloudCredentials>(c => c.ApiKey == "wrong"), null, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CloudApiException(HttpStatusCode.NotFound, "Not found."));
        SetUpCheck(ProjectId, "right");

        CloudConnection? connection = await Connector().ConnectAsync(ProjectId, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.EqualTo(new CloudConnection(ProjectId, "right", SaveApiKey: true)));
        _prompter.Verify(p => p.AskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Interactive_EmptyKey_ReturnsNullWithoutChecking()
    {
        SetUpAnswers(id: ProjectId, key: "  ");

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.Null);
        Assert.That(_cloudApi.Invocations, Is.Empty);
    }

    [Test]
    public async Task Interactive_EmptyKeyAtTheRetry_ReturnsNull()
    {
        SetUpAnswers(id: ProjectId);
        _prompter.SetupSequence(p => p.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>()))
            .ReturnsAsync("wrong")
            .ReturnsAsync(string.Empty);
        _prompter.Setup(p => p.AskAsync(CloudConnector.ProjectIdRetryQuestion, ProjectId, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _cloudApi.Setup(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CloudApiException(HttpStatusCode.Unauthorized, "Rejected."));

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.Null);
        _cloudApi.Verify(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Interactive_UnparsableResponse_WarnsAndReturnsNull()
    {
        SetUpAnswers(id: ProjectId, key: "secret-key-1");
        _cloudApi.Setup(api => api.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new System.Text.Json.JsonException("The response isn't JSON."));

        CloudConnection? connection = await Connector().ConnectAsync(null, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.Null);
        Assert.That(Warnings(), Has.Some.Contain("couldn't be checked").And.Some.Contain("The response isn't JSON."));
        string output = string.Join(Environment.NewLine, _reporter.Invocations.SelectMany(i => i.Arguments).Select(a => a?.ToString()));
        Assert.That(output, Does.Not.Contain("secret-key-1"));
    }

    [Test]
    public void CloudConnection_ToString_DoesNotPrintTheKey()
        => Assert.That(new CloudConnection(ProjectId, "secret-key-1", SaveApiKey: true).ToString(), Does.Not.Contain("secret-key-1").And.Contain(ProjectId));

    private CloudConnector Connector() => new(_cloudApi.Object, _prompter.Object, _environment, _reporter.Object);

    private void SetUpAnswers(string id, string? key = null)
    {
        _prompter.Setup(p => p.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(id);
        if (key is not null)
        {
            _prompter.Setup(p => p.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(key);
        }
    }

    private void SetUpCheck(string projectId, string apiKey)
        => _cloudApi.Setup(api => api.GetLatestDeploymentIdAsync(It.Is<CloudCredentials>(c => c.ProjectId == projectId && c.ApiKey == apiKey), null, false, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);

    [Test]
    public async Task Interactive_UnreadableCredentialsFile_IsNotConnectedWithoutAskingOrChecking()
    {
        string file = new CloudCredentialsStore(_environment.DataDirectory).PathFor(ProjectId);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "not json");

        CloudConnection? connection = await Connector().ConnectAsync(ProjectId, interactive: true, CancellationToken.None);

        Assert.That(connection, Is.Null);
        Assert.That(Warnings().Single(), Does.Contain(file));
        _prompter.Verify(p => p.AskOptionalSecretAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _cloudApi.Verify(c => c.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), It.IsAny<string?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private void SaveKey(string projectId, string apiKey)
        => new CloudCredentialsStore(_environment.DataDirectory).Write(new CloudCredentialsFile { ProjectId = projectId, ApiKey = apiKey });

    private List<string> Warnings()
        => _reporter.Invocations.Where(i => i.Method.Name == nameof(IReporter.Warning)).Select(i => (string)i.Arguments[0]!).ToList();
}
