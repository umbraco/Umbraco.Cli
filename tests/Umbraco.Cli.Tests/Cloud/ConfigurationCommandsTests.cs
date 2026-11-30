using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class ConfigurationCommandsTests
{
    private const string Values = """
        { "projectId": "00000000-0000-0000-0000-000000000001", "environmentAlias": "development",
          "environmentVariables": [ { "name": "UMBRACO_DEPLOY_API_SECRET", "value": "s3cr3t-value" }, { "name": "Umbraco:CMS:Identity:ClientSecret", "value": "other-s3cr3t" } ] }
        """;

    private const string NoDeployments = """{ "projectId": "00000000-0000-0000-0000-000000000001", "data": [], "totalItems": 0 }""";

    private FakeEnvironment _environment = null!;
    private FakeHttpMessageHandler _handler = null!;
    private Mock<IGit> _git = null!;
    private Mock<IPrompter> _prompter = null!;
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        _environment = new FakeEnvironment(_directory);
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-000000000001";
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _handler = new FakeHttpMessageHandler();
        _git = new Mock<IGit>();
        _prompter = new Mock<IPrompter>(MockBehavior.Strict);
        _git.Setup(x => x.GetRepositoryRootAsync(_directory, It.IsAny<CancellationToken>())).ReturnsAsync(_directory);
    }

    [TearDown]
    public void TearDown()
    {
        _handler.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public async Task Pull_WritesTheValuesAndIgnoresTheFileWithoutPrintingThem()
    {
        _handler.Respond(HttpStatusCode.OK, Values);
        File.WriteAllText(Path.Combine(_directory, ".gitignore"), "bin/");

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        IReadOnlyDictionary<string, string> written = LocalEnvironmentFile.Read(Path.Combine(_directory, LocalEnvironmentFile.FileName));
        Assert.That(written["UMBRACO_DEPLOY_API_SECRET"], Is.EqualTo("s3cr3t-value"));
        Assert.That(written["Umbraco__CMS__Identity__ClientSecret"], Is.EqualTo("other-s3cr3t"));
        Assert.That(File.ReadAllText(Path.Combine(_directory, ".gitignore")), Is.EqualTo("bin/\n\n# Local development configuration for Umbraco Cloud (umbraco cloud configuration init and pull)\n/.env.umbraco\n"));
        Assert.That(result.Stdout, Does.Contain("UMBRACO_DEPLOY_API_SECRET").And.Contain("Added /.env.umbraco to .gitignore"));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
        Assert.That(_handler.Requests.Single().Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/configuration"));
    }

    [Test]
    public async Task Pull_AlreadyIgnored_LeavesTheGitignoreAlone()
    {
        _handler.Respond(HttpStatusCode.OK, Values);
        _git.Setup(x => x.IsIgnoredAsync(_directory, LocalEnvironmentFile.FileName, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["gitignoreUpdated"]!.GetValue<bool>(), Is.False);
        Assert.That(json["names"]!.AsArray().Select(name => name!.GetValue<string>()), Is.EqualTo(new[] { "UMBRACO_DEPLOY_API_SECRET", "Umbraco__CMS__Identity__ClientSecret" }));
        Assert.That(File.Exists(Path.Combine(_directory, ".gitignore")), Is.False);
        Assert.That(result.Stdout, Does.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task Pull_OutsideAGitRepository_IgnoresTheFileForWhenItIsOne()
    {
        _handler.Respond(HttpStatusCode.OK, Values);
        _git.Setup(x => x.GetRepositoryRootAsync(_directory, It.IsAny<CancellationToken>())).ReturnsAsync((string?)null);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_directory, LocalEnvironmentFile.FileName)), Is.True);
        Assert.That(File.ReadAllLines(Path.Combine(_directory, ".gitignore")), Does.Contain("/.env.umbraco"));
        Assert.That(result.Stdout, Does.Contain("Added /.env.umbraco to .gitignore"));
        Assert.That(result.Stderr, Does.Not.Contain("warning"));

        // A second pull finds the rule without asking git
        _handler.Respond(HttpStatusCode.OK, Values);
        CliResult again = await RunAsync("cloud", "configuration", "pull");

        Assert.That(again.Stdout, Does.Not.Contain("Added /.env.umbraco to .gitignore"));
        Assert.That(File.ReadAllLines(Path.Combine(_directory, ".gitignore")).Count(line => line == "/.env.umbraco"), Is.EqualTo(1));
    }

    [Test]
    public async Task Pull_MissingApiKey_ExplainsWhereToGetIt()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain(CloudCredentialsResolver.ApiKeyVariable).And.Contain("CI/CD Flow"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Pull_ProjectNotFound_FailsWithoutWritingAFile()
    {
        _handler.Respond(HttpStatusCode.NotFound, """{ "title": "Project was not found", "status": 404 }""");

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("404").And.Contain("Project was not found"));
        Assert.That(File.Exists(Path.Combine(_directory, LocalEnvironmentFile.FileName)), Is.False);
    }

    [Test]
    public async Task Pull_WritesTheEnvironmentVariablesAsTheyAre()
    {
        _handler.Respond(HttpStatusCode.OK, """
            { "environmentAlias": "development", "environmentVariables": [
              { "name": "Umbraco__Cloud__Deploy__Settings__ApiKey", "value": "s3cr3t-value" },
              { "name": "Umbraco__Licenses__Products__Umbraco.Deploy", "value": "UMBRACO-CLOUD" } ] }
            """);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        IReadOnlyDictionary<string, string> written = ReadSavedFile();
        Assert.That(written["Umbraco__Cloud__Deploy__Settings__ApiKey"], Is.EqualTo("s3cr3t-value"));
        Assert.That(written["Umbraco__Licenses__Products__Umbraco.Deploy"], Is.EqualTo("UMBRACO-CLOUD"));
        Assert.That(result.Stdout, Does.Contain("from the development environment"));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task Pull_WithAnEnvironment_PullsThatEnvironment()
    {
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-e", "flex-1", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.Query, Is.EqualTo("?environmentAlias=flex-1"));
        Assert.That(JsonNode.Parse(result.Stdout)!["environment"]!.GetValue<string>(), Is.EqualTo("development"));
    }

    [Test]
    public async Task Pull_UnknownEnvironment_FailsWithoutWritingAFile()
    {
        _handler
            .Respond(HttpStatusCode.NotFound, """{ "title": "Environment was not found", "detail": "Project 00000000-0000-0000-0000-000000000001 has no environment with alias nope", "status": 404 }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-e", "nope");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'nope'").And.Contain("The available aliases are: dev, live."));
        Assert.That(File.Exists(Path.Combine(_directory, LocalEnvironmentFile.FileName)), Is.False);
    }

    [Test]
    public async Task Pull_UnknownEnvironment_EnvironmentsLookupFails_KeepsTheMessage()
    {
        _handler
            .Respond(HttpStatusCode.NotFound, """{ "title": "Environment was not found", "status": 404 }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.Malformed);

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-e", "nope");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'nope'").And.Contain("Check the alias of the environment in the Umbraco Cloud Portal."));
    }

    [Test]
    public async Task Init_PullsTheDefaultEnvironment()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "init", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        RecordedRequest pull = _handler.Requests.Last();
        Assert.That(pull.Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/configuration"));
        Assert.That(pull.Uri.Query, Is.Empty);
        Assert.That(JsonNode.Parse(result.Stdout)!["environment"]!.GetValue<string>(), Is.EqualTo("development"));
    }

    [Test]
    public async Task Pull_UsesTheStoredKey()
    {
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
        StoreKey("00000000-0000-0000-0000-000000000001", "key-from-file");
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("key-from-file"));
    }

    [Test]
    public async Task Pull_KeepsTheSavedCredentialsAndNeverPullsThem()
    {
        File.WriteAllText(
            Path.Combine(_directory, LocalEnvironmentFile.FileName),
            $"{CloudCredentialsResolver.ProjectIdVariable}=00000000-0000-0000-0000-000000000001\n{CloudCredentialsResolver.ApiKeyVariable}=key-1\nOLD_VALUE=stale\n");
        _handler.Respond(HttpStatusCode.OK, $$"""{ "environmentAlias": "development", "environmentVariables": [ { "name": "UMBRACO_DEPLOY_API_SECRET", "value": "s3cr3t-value" }, { "name": "{{CloudCredentialsResolver.ApiKeyVariable}}", "value": "pulled-key" } ] }""");

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        IReadOnlyDictionary<string, string> written = LocalEnvironmentFile.Read(Path.Combine(_directory, LocalEnvironmentFile.FileName));
        Assert.That(written, Is.EquivalentTo(new Dictionary<string, string>
        {
            [CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-000000000001",
            [CloudCredentialsResolver.ApiKeyVariable] = "key-1",
            ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t-value",
        }));
        Assert.That(JsonNode.Parse(result.Stdout)!["names"]!.AsArray().Select(name => name!.GetValue<string>()), Is.EqualTo(new[] { "UMBRACO_DEPLOY_API_SECRET" }));
    }

    [Test]
    public async Task Init_WithEnvironmentVariables_ChecksSavesAndPullsWithoutPrintingTheKey()
    {
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "s3cr3t-key";
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values);
        File.WriteAllText(Path.Combine(_directory, ".gitignore"), "bin/\n");

        CliResult result = await RunAsync("cloud", "configuration", "init");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        IReadOnlyDictionary<string, string> written = LocalEnvironmentFile.Read(Path.Combine(_directory, LocalEnvironmentFile.FileName));
        Assert.That(written[CloudCredentialsResolver.ProjectIdVariable], Is.EqualTo("00000000-0000-0000-0000-000000000001"));
        Assert.That(written[CloudCredentialsResolver.ApiKeyVariable], Is.EqualTo("s3cr3t-key"));
        Assert.That(written["UMBRACO_DEPLOY_API_SECRET"], Is.EqualTo("s3cr3t-value"));
        Assert.That(File.ReadAllText(Path.Combine(_directory, ".gitignore")), Does.Contain("/.env.umbraco"));
        Assert.That(_handler.Requests.Select(request => request.Uri.AbsolutePath), Is.EqualTo(new[] { "/v2/projects/00000000-0000-0000-0000-000000000001/deployments", "/v2/projects/00000000-0000-0000-0000-000000000001/configuration" }));
        Assert.That(result.Stdout, Does.Contain("Saved the project ID (00000000-0000-0000-0000-000000000001)").And.Contain("Pulled 2 configuration values"));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task Init_Interactive_AsksForTheProjectIdAndTheKeyWithoutEchoingIt()
    {
        _environment.Variables.Clear();
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter.Setup(x => x.AskAsync("Umbraco Cloud project ID:", string.Empty, It.IsAny<CancellationToken>())).ReturnsAsync(" 00000000-0000-0000-0000-000000000002 ");
        _prompter.Setup(x => x.AskSecretAsync("CI/CD API key:", It.IsAny<CancellationToken>())).ReturnsAsync("key-2");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "init", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        IReadOnlyDictionary<string, string> written = LocalEnvironmentFile.Read(Path.Combine(_directory, LocalEnvironmentFile.FileName));
        Assert.That(written[CloudCredentialsResolver.ProjectIdVariable], Is.EqualTo("00000000-0000-0000-0000-000000000002"));
        Assert.That(written[CloudCredentialsResolver.ApiKeyVariable], Is.EqualTo("key-2"));
        Assert.That(_handler.Requests.Single().Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("key-2"));
        Assert.That(result.Stdout, Does.Contain("umbraco cloud configuration pull"));
    }

    [Test]
    public async Task Init_ProjectIdOption_TakesPrecedenceAndKeepsOtherValues()
    {
        File.WriteAllText(Path.Combine(_directory, LocalEnvironmentFile.FileName), "UMBRACO_DEPLOY_API_SECRET=s3cr3t-value\n");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "init", "--project-id", "00000000-0000-0000-0000-000000000003", "--no-pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        IReadOnlyDictionary<string, string> written = LocalEnvironmentFile.Read(Path.Combine(_directory, LocalEnvironmentFile.FileName));
        Assert.That(written[CloudCredentialsResolver.ProjectIdVariable], Is.EqualTo("00000000-0000-0000-0000-000000000003"));
        Assert.That(written["UMBRACO_DEPLOY_API_SECRET"], Is.EqualTo("s3cr3t-value"));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["projectId"]!.GetValue<string>(), Is.EqualTo("00000000-0000-0000-0000-000000000003"));
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("skipped"));
        Assert.That(result.Stdout, Does.Not.Contain("key-1"));
    }

    [Test]
    public async Task Init_WithAnApiUrl_UsesItWithoutSavingIt()
    {
        _environment.Variables[ServiceRegistration.ApiUrlVariable] = "https://api.dev.test";
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "init");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Select(request => request.Uri.Host), Is.All.EqualTo("api.dev.test"));
        Assert.That(ReadSavedFile().ContainsKey(ServiceRegistration.ApiUrlVariable), Is.False);
    }

    [Test]
    public async Task Pull_AnApiUrlInTheFile_IsIgnoredSoTheKeyIsNotSentThereAndIsRemoved()
    {
        _environment.Variables.Clear();
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-000000000001";
        StoreKey("00000000-0000-0000-0000-000000000001", "key-1");
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        File.WriteAllText(
            Path.Combine(_directory, LocalEnvironmentFile.FileName),
            $"{CloudCredentialsResolver.ProjectIdVariable}=00000000-0000-0000-0000-000000000001\n{CloudCredentialsResolver.ApiKeyVariable}=key-1\n{ServiceRegistration.ApiUrlVariable}=https://not-umbraco.test\n");
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.Host, Is.EqualTo("api.cloud.umbraco.com"));
        Assert.That(ReadSavedFile().ContainsKey(ServiceRegistration.ApiUrlVariable), Is.False);
    }

    [Test]
    public async Task Pull_ADockerImageTagInTheFile_IsRemoved()
    {
        _environment.Variables.Clear();
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-000000000001";
        StoreKey("00000000-0000-0000-0000-000000000001", "key-1");
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        File.WriteAllText(
            Path.Combine(_directory, LocalEnvironmentFile.FileName),
            $"{CloudCredentialsResolver.ProjectIdVariable}=00000000-0000-0000-0000-000000000001\n{CloudCredentialsResolver.ApiKeyVariable}=key-1\n{DeployCommandHandler.DockerImageTagVariable}=from-file\n");
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadSavedFile().ContainsKey(DeployCommandHandler.DockerImageTagVariable), Is.False);
    }

    [Test]
    public async Task Init_WithADockerImageTagInTheFile_RemovesIt()
    {
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        File.WriteAllText(Path.Combine(_directory, LocalEnvironmentFile.FileName), $"{DeployCommandHandler.DockerImageTagVariable}=from-file\n");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "init", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadSavedFile().ContainsKey(DeployCommandHandler.DockerImageTagVariable), Is.False);
    }

    [Test]
    public async Task Init_RunAgainInteractively_AsksForTheKeyAgainWithTheSavedProjectIdAsDefault()
    {
        _environment.Variables.Clear();
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        WriteSavedFile("00000000-0000-0000-0000-000000000001", "old-key");
        _prompter.Setup(x => x.AskAsync("Umbraco Cloud project ID:", "00000000-0000-0000-0000-000000000001", It.IsAny<CancellationToken>())).ReturnsAsync("00000000-0000-0000-0000-000000000001");
        _prompter.Setup(x => x.AskSecretAsync("CI/CD API key:", It.IsAny<CancellationToken>())).ReturnsAsync("new-key");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "init", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("new-key"));
        Assert.That(ReadSavedFile()[CloudCredentialsResolver.ApiKeyVariable], Is.EqualTo("new-key"));
    }

    [Test]
    public async Task Init_NonInteractive_ReusesTheSavedProjectIdAndKey()
    {
        _environment.Variables.Clear();
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        WriteSavedFile("00000000-0000-0000-0000-000000000001", "saved-key");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "init", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("saved-key"));
    }

    [Test]
    public async Task Init_NonInteractive_FindsTheProjectIdInUmbracoCloudJson()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        File.WriteAllText(Path.Combine(_directory, "umbraco-cloud.json"), """{ "Deploy": { "Project": { "Id": "00000000-0000-0000-0000-000000000007" } } }""");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "init", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadSavedFile()[CloudCredentialsResolver.ProjectIdVariable], Is.EqualTo("00000000-0000-0000-0000-000000000007"));
    }

    [Test]
    public async Task Init_AnotherProject_DropsThePulledValuesOfTheOldOne()
    {
        File.WriteAllText(
            Path.Combine(_directory, LocalEnvironmentFile.FileName),
            $"{CloudCredentialsResolver.ProjectIdVariable}=00000000-0000-0000-0000-000000000010\n{CloudCredentialsResolver.ApiKeyVariable}=old-key\nUMBRACO_DEPLOY_API_SECRET=old-s3cr3t\n");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "init", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadSavedFile(), Is.EquivalentTo(new Dictionary<string, string>
        {
            [CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-000000000001",
            [CloudCredentialsResolver.ApiKeyVariable] = "key-1",
        }));
    }

    [Test]
    public async Task Pull_FileSavedForAnotherProject_FailsWithoutChangingIt()
    {
        WriteSavedFile("00000000-0000-0000-0000-000000000012", "other-key");
        string before = File.ReadAllText(Path.Combine(_directory, LocalEnvironmentFile.FileName));

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("00000000-0000-0000-0000-000000000012").And.Contain("umbraco cloud configuration init"));
        Assert.That(_handler.Requests, Is.Empty);
        Assert.That(File.ReadAllText(Path.Combine(_directory, LocalEnvironmentFile.FileName)), Is.EqualTo(before));
    }

    [Test]
    public async Task Pull_FileSavedForAnotherProjectWithAnEnvironment_KeepsThatErrorWithoutAskingUmbracoCloud()
    {
        // A failure before the configuration is requested says nothing about the alias
        WriteSavedFile("00000000-0000-0000-0000-000000000012", "other-key");

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-e", "stage");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("00000000-0000-0000-0000-000000000012").And.Not.Contain("has no environment"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task InitAndPull_FileTrackedByGit_RefuseToWriteSecretsIntoIt()
    {
        File.WriteAllText(Path.Combine(_directory, LocalEnvironmentFile.FileName), "COMMITTED=1\n");
        _git.Setup(x => x.IsTrackedAsync(_directory, LocalEnvironmentFile.FileName, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult init = await RunAsync("cloud", "configuration", "init");
        CliResult pull = await RunAsync("cloud", "configuration", "pull");

        Assert.That(init.ExitCode, Is.EqualTo(ExitCodes.Error), init.ToString());
        Assert.That(init.Stderr, Does.Contain("committed to git").And.Contain("git rm --cached .env.umbraco"));
        Assert.That(pull.ExitCode, Is.EqualTo(ExitCodes.Error), pull.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_directory, LocalEnvironmentFile.FileName)), Is.EqualTo("COMMITTED=1\n"));
    }

    [Test]
    public async Task Pull_OutsideAGitRepositoryFromASubdirectory_UsesTheFileAbove()
    {
        _environment.Variables.Clear();
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-000000000001";
        StoreKey("00000000-0000-0000-0000-000000000001", "key-1");
        WriteSavedFile("00000000-0000-0000-0000-000000000001", "key-1");
        string subdirectory = Path.Combine(_directory, "src");
        Directory.CreateDirectory(subdirectory);
        _environment.CurrentDirectory = subdirectory;
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(subdirectory, LocalEnvironmentFile.FileName)), Is.False);
        Assert.That(ReadSavedFile()[CloudCredentialsResolver.ApiKeyVariable], Is.EqualTo("key-1"));
        Assert.That(ReadSavedFile()["UMBRACO_DEPLOY_API_SECRET"], Is.EqualTo("s3cr3t-value"));
    }

    [Test]
    public async Task Init_NonInteractiveWithoutTheKey_ExplainsWhereToGetIt()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);

        CliResult result = await RunAsync("cloud", "configuration", "init");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain(CloudCredentialsResolver.ApiKeyVariable).And.Contain("CI/CD Flow"));
        Assert.That(_handler.Requests, Is.Empty);
        Assert.That(File.Exists(Path.Combine(_directory, LocalEnvironmentFile.FileName)), Is.False);
    }

    [Test]
    public async Task Init_RejectedCredentials_SavesNothing()
    {
        _handler.Respond(HttpStatusCode.Unauthorized);

        CliResult result = await RunAsync("cloud", "configuration", "init");

        Assert.That(result.ExitCode, Is.Not.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("401"));
        Assert.That(File.Exists(Path.Combine(_directory, LocalEnvironmentFile.FileName)), Is.False);
    }

    [Test]
    public async Task Init_EndpointNotAvailable_KeepsTheCredentialsAndWarns()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.NotFound);

        CliResult result = await RunAsync("cloud", "configuration", "init");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(LocalEnvironmentFile.Read(Path.Combine(_directory, LocalEnvironmentFile.FileName)).Keys, Is.EquivalentTo(new[] { CloudCredentialsResolver.ProjectIdVariable, CloudCredentialsResolver.ApiKeyVariable }));
        Assert.That(result.Stderr, Does.Contain("Couldn't pull the configuration").And.Contain("umbraco cloud configuration pull"));
    }

    [Test]
    public async Task Pull_ListsEachNameOnItsOwnLine()
    {
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Lines(result.Stdout), Is.SupersetOf(new[]
        {
            $"Wrote 2 configuration values from the development environment to {Path.Combine(_directory, LocalEnvironmentFile.FileName)}:",
            "  - UMBRACO_DEPLOY_API_SECRET",
            "  - Umbraco__CMS__Identity__ClientSecret",
        }));
    }

    [Test]
    public async Task Init_ListsEachNameOnItsOwnLine()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "init");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Lines(result.Stdout), Is.SupersetOf(new[]
        {
            "  Pulled 2 configuration values from the development environment:",
            "    - UMBRACO_DEPLOY_API_SECRET",
            "    - Umbraco__CMS__Identity__ClientSecret",
        }));
    }

    [TestCase("")]
    [TestCase(" ")]
    public async Task Pull_BlankEnvironment_IsAUsageError(string alias)
    {
        CliResult result = await RunAsync("cloud", "configuration", "pull", "-e", alias);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--environment"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Init_NoConfiguration_NamesTheEnvironment()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, """{ "environmentAlias": "development", "environmentVariables": [] }""");

        CliResult result = await RunAsync("cloud", "configuration", "init");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("Umbraco Cloud has no configuration for this project from the development environment."));
    }

    [Test]
    public async Task Secrets_NoLongerExists()
    {
        CliResult result = await RunAsync("cloud", "secrets", "pull");

        Assert.That(result.ExitCode, Is.Not.EqualTo(ExitCodes.Success));
        Assert.That(_handler.Requests, Is.Empty);
    }

    private static string[] Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private void WriteSavedFile(string projectId, string apiKey)
        => File.WriteAllText(
            Path.Combine(_directory, LocalEnvironmentFile.FileName),
            $"{CloudCredentialsResolver.ProjectIdVariable}={projectId}\n{CloudCredentialsResolver.ApiKeyVariable}={apiKey}\n");

    private void StoreKey(string projectId, string apiKey)
        => new CloudCredentialsStore(_environment.DataDirectory).Write(new CloudCredentialsFile { ProjectId = projectId, ApiKey = apiKey });

    private IReadOnlyDictionary<string, string> ReadSavedFile() => LocalEnvironmentFile.Read(Path.Combine(_directory, LocalEnvironmentFile.FileName));

    private Task<CliResult> RunAsync(params string[] args)
        => CliRunner.RunAsync(
            _environment,
            services =>
            {
                services.AddSingleton(_git.Object);
                services.AddSingleton(_prompter.Object);
                services.AddHttpClient<ICloudApiClient, CloudApiClient>().ConfigurePrimaryHttpMessageHandler(() => _handler);
            },
            args);
}
