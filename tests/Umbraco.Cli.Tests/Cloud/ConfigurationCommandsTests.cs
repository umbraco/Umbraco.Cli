using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Deployments;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.UserSecrets;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class ConfigurationCommandsTests
{
    private const string ProjectId = "00000000-0000-0000-0000-000000000001";

    private const string FixedId = "umbraco-cloud-" + ProjectId;

    private const string Values = """
        { "projectId": "00000000-0000-0000-0000-000000000001", "environmentAlias": "development",
          "environmentVariables": [ { "name": "UMBRACO_DEPLOY_API_SECRET", "value": "s3cr3t-value" }, { "name": "Umbraco__CMS__Identity__ClientSecret", "value": "other-s3cr3t" } ] }
        """;

    /// <summary>
    /// Configuration with an Umbraco:Cloud value, which Umbraco Deploy reads only from environment variables (so the temporary composer is added).
    /// </summary>
    private const string UmbracoCloudValues = """
        { "environmentAlias": "development", "environmentVariables": [
          { "name": "Umbraco__Cloud__Deploy__Settings__ApiKey", "value": "s3cr3t-key" },
          { "name": "Umbraco__CMS__Global__Id", "value": "s3cr3t-id" } ] }
        """;

    private const string ComposerFileName = "UmbracoCloudEnvironmentComposer.cs";

    private const string NoDeployments = """{ "projectId": "00000000-0000-0000-0000-000000000001", "data": [], "totalItems": 0 }""";

    private FakeEnvironment _environment = null!;
    private FakeHttpMessageHandler _handler = null!;
    private Mock<IPrompter> _prompter = null!;
    private string _root = null!;
    private string _directory = null!;
    private string _appData = null!;

    private string Csproj => Path.Combine(_directory, "Site.csproj");

    private string ComposerPath => Path.Combine(_directory, ComposerFileName);

    private string GitignorePath => Path.Combine(_directory, ".gitignore");

    [SetUp]
    public void SetUp()
    {
        // The repository, and the profile (user secrets and the CLI's data directory) outside it
        _root = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        _directory = Path.Combine(_root, "repository");
        _appData = Path.Combine(_root, "appdata");
        Directory.CreateDirectory(_directory);
        _environment = new FakeEnvironment(_directory) { DataDirectory = Path.Combine(_root, "data") };
        _environment.Variables["APPDATA"] = _appData;
        _environment.Variables["HOME"] = Path.Combine(_root, "home");
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _handler = new FakeHttpMessageHandler();
        _prompter = new Mock<IPrompter>(MockBehavior.Strict);
        WriteCsproj(FixedId);
    }

    [TearDown]
    public void TearDown()
    {
        _handler.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Test]
    public async Task Pull_WritesConfigurationKeysToUserSecrets()
    {
        _handler.Respond(HttpStatusCode.OK, """
            { "environmentAlias": "development", "environmentVariables": [
              { "name": "Umbraco__CMS__Global__Id", "value": "s3cr3t-id" },
              { "name": "Umbraco__Licenses__Products__Umbraco.Deploy", "value": "s3cr3t-licence" },
              { "name": "Umbraco:CMS:Identity:ClientSecret", "value": "s3cr3t-client" },
              { "name": "UMBRACO_DEPLOY_API_SECRET", "value": "s3cr3t-value" } ] }
            """);

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadSecrets(), Is.EquivalentTo(new Dictionary<string, string>
        {
            ["Umbraco:CMS:Global:Id"] = "s3cr3t-id",
            ["Umbraco:Licenses:Products:Umbraco.Deploy"] = "s3cr3t-licence",
            ["Umbraco:CMS:Identity:ClientSecret"] = "s3cr3t-client",
            ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t-value",
        }));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(Names(json), Is.EqualTo(new[] { "UMBRACO_DEPLOY_API_SECRET", "Umbraco:CMS:Global:Id", "Umbraco:CMS:Identity:ClientSecret", "Umbraco:Licenses:Products:Umbraco.Deploy" }));
        Assert.That(json["project"]!.GetValue<string>(), Is.EqualTo(Csproj));
        Assert.That(json["userSecretsId"]!.GetValue<string>(), Is.EqualTo(FixedId));
        Assert.That(json["secretsFile"]!.GetValue<string>(), Is.EqualTo(SecretsPath(FixedId)));
        Assert.That(json["environment"]!.GetValue<string>(), Is.EqualTo("development"));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
        Assert.That(_handler.Requests.Single().Uri.AbsolutePath, Is.EqualTo($"/v2/projects/{ProjectId}/configuration"));
        Assert.That(Directory.GetFileSystemEntries(_directory), Is.EqualTo(new[] { Csproj }));
    }

    [Test]
    public async Task Pull_RemovesOnlyStalePulledKeys()
    {
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, PulledKeys = ["A", "B"] });
        WriteSecrets(FixedId, """{ "A": "old-a", "B": "old-b", "Mine": "mine" }""");
        _handler.Respond(HttpStatusCode.OK, """{ "environmentVariables": [ { "name": "B", "value": "new-b" }, { "name": "C", "value": "new-c" } ] }""");

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadSecrets(), Is.EquivalentTo(new Dictionary<string, string> { ["B"] = "new-b", ["C"] = "new-c", ["Mine"] = "mine" }));
        CloudCredentialsFile credentials = ReadCredentials()!;
        Assert.That(credentials.PulledKeys, Is.EqualTo(new[] { "B", "C" }));
        Assert.That(credentials.ApiKey, Is.Null, "a pull never saves the key from the environment variable");
        Assert.That(JsonNode.Parse(result.Stdout)!["removed"]!.AsArray().Select(name => name!.GetValue<string>()), Is.EqualTo(new[] { "A" }));
    }

    [Test]
    public async Task Pull_RemovedStaleKeys_SaysSo()
    {
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, PulledKeys = ["A", "B"] });
        WriteSecrets(FixedId, """{ "A": "old-a", "B": "old-b", "Mine": "mine" }""");
        _handler.Respond(HttpStatusCode.OK, """{ "environmentVariables": [ { "name": "B", "value": "new-b" } ] }""");

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Lines(result.Stdout), Is.SupersetOf(new[]
        {
            "Removed 1 value of the previous pull that Umbraco Cloud no longer has:",
            "  - A",
        }));
    }

    [Test]
    public async Task Pull_NoConfiguration_SaysWhichValuesOfThePreviousPullWereRemoved()
    {
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, PulledKeys = ["A", "B"] });
        WriteSecrets(FixedId, """{ "A": "old-a", "B": "old-b", "Mine": "mine" }""");
        _handler.Respond(HttpStatusCode.OK, """{ "environmentAlias": "development", "environmentVariables": [] }""");

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadSecrets(), Is.EquivalentTo(new Dictionary<string, string> { ["Mine"] = "mine" }));
        Assert.That(Lines(result.Stdout), Is.SupersetOf(new[]
        {
            $"Umbraco Cloud has no configuration for this project from the development environment, so no values were written to the user secrets of Site.csproj ({FixedId}).",
            "Removed 2 values of the previous pull that Umbraco Cloud no longer has:",
            "  - A",
            "  - B",
        }));
    }

    [Test]
    public async Task Pull_StaleKeyInsideTheDevelopersArray_WarnsAndKeepsIt()
    {
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, PulledKeys = ["Umbraco:CMS:Hosting:0"] });
        WriteSecrets(FixedId, """{ "Umbraco": { "CMS": { "Hosting": [ "a" ] } } }""");
        _handler.Respond(HttpStatusCode.OK, """{ "environmentVariables": [ { "name": "B", "value": "new-b" } ] }""");

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Umbraco:CMS:Hosting:0"));
        Assert.That(ReadSecrets(), Is.EquivalentTo(new Dictionary<string, string> { ["Umbraco:CMS:Hosting:0"] = "a", ["B"] = "new-b" }));
        Assert.That(ReadCredentials()!.PulledKeys, Is.EqualTo(new[] { "B" }));
    }

    [Test]
    public async Task Pull_SecretsFileCannotBeWritten_StillRecordsTheNewKeys()
    {
        // The pulled keys are recorded before secrets.json is written, so a later pull can always remove what this one wrote
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, PulledKeys = ["A"] });
        Directory.CreateDirectory(SecretsPath(FixedId));
        _handler.Respond(HttpStatusCode.OK, """{ "environmentVariables": [ { "name": "B", "value": "new-b" } ] }""");

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.Not.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadCredentials()!.PulledKeys, Is.EquivalentTo(new[] { "A", "B" }));
    }

    [Test]
    public async Task Pull_KeyExistsNested_ReplacesItInPlace()
    {
        WriteSecrets(FixedId, """{ "Umbraco": { "CMS": { "Global": { "Id": "old" } } } }""");
        _handler.Respond(HttpStatusCode.OK, """{ "environmentVariables": [ { "name": "Umbraco__CMS__Global__Id", "value": "new" } ] }""");

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(SecretsPath(FixedId)), Does.Not.Contain("Umbraco:CMS"));
        Assert.That(ReadSecrets(), Is.EquivalentTo(new Dictionary<string, string> { ["Umbraco:CMS:Global:Id"] = "new" }));
    }

    [Test]
    public async Task Pull_NoUserSecretsId_IsUsageErrorAndLeavesCsprojUntouched()
    {
        WriteCsproj(null);
        byte[] before = File.ReadAllBytes(Csproj);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Site.csproj has no UserSecretsId for Umbraco Cloud project " + ProjectId).And.Contain("umbraco cloud configuration connect"));
        Assert.That(File.ReadAllBytes(Csproj), Is.EqualTo(before));
        Assert.That(_handler.Requests, Is.Empty);
        Assert.That(File.Exists(SecretsPath(FixedId)), Is.False);
    }

    [Test]
    public async Task Pull_NoProject_IsUsageError()
    {
        File.Delete(Csproj);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("This repository has no UserSecretsId for Umbraco Cloud project " + ProjectId).And.Contain("umbraco cloud configuration connect"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [TestCase(null)]
    [TestCase("stage")]
    public async Task Pull_UserSecretsIdOfAnotherProject_IsUsageErrorWithoutAskingUmbracoCloud(string? environment)
    {
        // A failure before the configuration is requested says nothing about the alias
        WriteCsproj("umbraco-cloud-00000000-0000-0000-0000-000000000012");
        string before = File.ReadAllText(Csproj);

        CliResult result = await RunAsync(environment is null ? ["cloud", "configuration", "pull"] : ["cloud", "configuration", "pull", "-e", environment]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain(ProjectId).And.Contain("umbraco cloud configuration connect").And.Not.Contain("has no environment"));
        Assert.That(_handler.Requests, Is.Empty);
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(before));
    }

    [Test]
    public async Task Pull_FailedRequest_WritesNothing()
    {
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, PulledKeys = ["A"] });
        WriteSecrets(FixedId, """{ "A": "old-a", "Mine": "mine" }""");
        string secretsBefore = File.ReadAllText(SecretsPath(FixedId));
        string credentialsBefore = File.ReadAllText(CredentialsPath());
        _handler.Respond(HttpStatusCode.NotFound, """{ "title": "Project was not found", "status": 404 }""");

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("404").And.Contain("Project was not found"));
        Assert.That(File.ReadAllText(SecretsPath(FixedId)), Is.EqualTo(secretsBefore));
        Assert.That(File.ReadAllText(CredentialsPath()), Is.EqualTo(credentialsBefore));
    }

    [Test]
    public async Task Pull_NeverWritesProcessOnlyVariables()
    {
        _environment.Variables[ServiceRegistration.ApiUrlVariable] = "https://api.dev.test";
        _environment.Variables[DeploymentsCreateCommandHandler.DockerImageTagVariable] = "tag-from-environment";
        _handler.Respond(HttpStatusCode.OK, $$"""
            { "environmentVariables": [
              { "name": "UMBRACO_DEPLOY_API_SECRET", "value": "s3cr3t-value" },
              { "name": "{{CloudCredentialsResolver.ProjectIdVariable}}", "value": "00000000-0000-0000-0000-000000000099" },
              { "name": "{{CloudCredentialsResolver.ApiKeyVariable}}", "value": "pulled-key" },
              { "name": "umbraco_cloud_api_key", "value": "pulled-key" },
              { "name": "{{ServiceRegistration.ApiUrlVariable}}", "value": "https://pulled.test" },
              { "name": "{{DeploymentsCreateCommandHandler.DockerImageTagVariable}}", "value": "pulled-tag" } ] }
            """);

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.Host, Is.EqualTo("api.dev.test"));
        Assert.That(ReadSecrets().Keys, Is.EqualTo(new[] { "UMBRACO_DEPLOY_API_SECRET" }));
        Assert.That(Names(JsonNode.Parse(result.Stdout)!), Is.EqualTo(new[] { "UMBRACO_DEPLOY_API_SECRET" }));
        foreach (string written in new[] { File.ReadAllText(SecretsPath(FixedId)), File.ReadAllText(CredentialsPath()) })
        {
            Assert.That(written, Does.Not.Contain("UMBRACO_CLOUD").IgnoreCase.And.Not.Contain("pulled-").And.Not.Contain("pulled.test").And.Not.Contain("api.dev.test").And.Not.Contain("tag-from-environment"));
        }

        Assert.That(ReadCredentials()!.ApiKey, Is.Null);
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
    public async Task Pull_UsesTheStoredKeyAndTheRepositoryProjectId()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, ApiKey = "key-from-file" });
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("key-from-file"));
        Assert.That(ReadCredentials()!.ApiKey, Is.EqualTo("key-from-file"), "the stored key is kept");
    }

    [Test]
    public async Task Pull_FromASubdirectoryOfTheRepository_FindsTheWebProject()
    {
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        File.Delete(Csproj);
        string project = Path.Combine(_directory, "src", "Site", "Site.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(project)!);
        File.WriteAllText(project, CsprojText(FixedId));
        string docs = Path.Combine(_directory, "docs");
        Directory.CreateDirectory(docs);
        _environment.CurrentDirectory = docs;
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, ApiKey = "key-1" });
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["project"]!.GetValue<string>(), Is.EqualTo(project));
        Assert.That(ReadSecrets()["UMBRACO_DEPLOY_API_SECRET"], Is.EqualTo("s3cr3t-value"));
        Assert.That(Directory.GetFiles(docs), Is.Empty);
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
        Assert.That(File.Exists(SecretsPath(FixedId)), Is.False);
        Assert.That(File.Exists(CredentialsPath()), Is.False);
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
    public async Task Pull_ListsEachNameOnItsOwnLine()
    {
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Lines(result.Stdout), Is.SupersetOf(new[]
        {
            $"Wrote 2 configuration values from the development environment to the user secrets of Site.csproj ({FixedId}):",
            "  - UMBRACO_DEPLOY_API_SECRET",
            "  - Umbraco:CMS:Identity:ClientSecret",
        }));
        Assert.That(Lines(result.Stdout.TrimEnd())[^1].Trim(), Is.EqualTo("The site reads them when it runs in Development."));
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
    public async Task Pull_CorruptCredentialsFile_IsAnErrorNamingTheFile()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
        Directory.CreateDirectory(Path.GetDirectoryName(CredentialsPath())!);
        File.WriteAllText(CredentialsPath(), """{ "projectId": "00000000-0000-0000-0000-000000000001", "apiKey": s3cr3t-key""");

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain(CredentialsPath()));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Pull_CorruptSecretsJson_IsAnErrorNamingTheFileAndWritesNothing()
    {
        WriteSecrets(FixedId, """{ "Mine": s3cr3t-mine""");
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull", "--verbose");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain(SecretsPath(FixedId)));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
        Assert.That(File.ReadAllText(SecretsPath(FixedId)), Is.EqualTo("""{ "Mine": s3cr3t-mine"""));
        Assert.That(File.Exists(CredentialsPath()), Is.False);
    }

    [Test]
    public async Task Pull_UmbracoCloudValues_AddsTheTemporaryComposerNextToTheProject()
    {
        _handler.Respond(HttpStatusCode.OK, UmbracoCloudValues);

        CliResult result = await RunAsync("cloud", "configuration", "pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Directory.GetFileSystemEntries(_directory), Is.EquivalentTo(new[] { Csproj, ComposerPath, GitignorePath }));
        string composer = File.ReadAllText(ComposerPath);
        Assert.That(composer, Does.Contain("[ComposeBefore(typeof(UmbracoDeployCloudComposer))]"));
        Assert.That(composer, Does.Contain("GetSection(\"Umbraco:Cloud\")"));
        Assert.That(composer, Does.Not.Contain("s3cr3t"), "the file never holds a value");
        Assert.That(Lines(File.ReadAllText(GitignorePath)), Does.Contain($"/{ComposerFileName}"));
        Assert.That(result.Stderr, Does.Contain($"Added {ComposerFileName}"));
        Assert.That(result.Stderr, Does.Contain($"Added /{ComposerFileName} to .gitignore"));
        Assert.That(JsonNode.Parse(result.Stdout)!["project"]!.GetValue<string>(), Is.EqualTo(Csproj), "the JSON output is unchanged");
    }

    [Test]
    public async Task Pull_ComposerAlreadyThere_LeavesItAndStillIgnoresIt()
    {
        File.WriteAllText(ComposerPath, "// mine");
        _handler.Respond(HttpStatusCode.OK, UmbracoCloudValues);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(ComposerPath), Is.EqualTo("// mine"));
        Assert.That(Lines(File.ReadAllText(GitignorePath)), Does.Contain($"/{ComposerFileName}"));
        Assert.That(result.Stderr, Does.Not.Contain($"Added {ComposerFileName}"));
    }

    [Test]
    public async Task Pull_NoUmbracoCloudValues_LeavesTheGitignoreAlone()
    {
        _handler.Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Path.Exists(GitignorePath), Is.False);
        Assert.That(Path.Exists(ComposerPath), Is.False);
    }

    [Test]
    public async Task Pull_ComposerPathIsADirectory_LeavesIt()
    {
        Directory.CreateDirectory(ComposerPath);
        _handler.Respond(HttpStatusCode.OK, UmbracoCloudValues);

        CliResult result = await RunAsync("cloud", "configuration", "pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Directory.Exists(ComposerPath), Is.True);
        Assert.That(result.Stderr, Does.Not.Contain($"Added {ComposerFileName}"));
    }

    [Test]
    public async Task Connect_AddsFixedIdSavesCredentialsAndPulls()
    {
        WriteCsproj(null);
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "s3cr3t-key";
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(CsprojText(FixedId)));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["csprojUpdated"]!.GetValue<bool>(), Is.True);
        Assert.That(json["projectId"]!.GetValue<string>(), Is.EqualTo(ProjectId));
        Assert.That(json["userSecretsId"]!.GetValue<string>(), Is.EqualTo(FixedId));
        Assert.That(json["project"]!.GetValue<string>(), Is.EqualTo(Csproj));
        Assert.That(json["secretsFile"]!.GetValue<string>(), Is.EqualTo(SecretsPath(FixedId)));
        Assert.That(json["credentialsFile"]!.GetValue<string>(), Is.EqualTo(CredentialsPath()));
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("pulled"));
        Assert.That(json["copiedValues"]!.GetValue<int>(), Is.Zero);
        CloudCredentialsFile credentials = ReadCredentials()!;
        Assert.That(credentials.ApiKey, Is.EqualTo("s3cr3t-key"));
        Assert.That(credentials.PulledKeys, Is.EqualTo(new[] { "UMBRACO_DEPLOY_API_SECRET", "Umbraco:CMS:Identity:ClientSecret" }));
        Assert.That(ReadSecrets()["UMBRACO_DEPLOY_API_SECRET"], Is.EqualTo("s3cr3t-value"));
        Assert.That(Directory.GetFileSystemEntries(_directory), Is.EqualTo(new[] { Csproj }), "nothing is written in the repository except the csproj");
        Assert.That(_handler.Requests.Select(request => request.Uri.AbsolutePath), Is.EqualTo(new[] { $"/v2/projects/{ProjectId}/deployments", $"/v2/projects/{ProjectId}/configuration" }));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task Connect_UmbracoCloudValues_AddsTheTemporaryComposer()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, UmbracoCloudValues);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(ComposerPath), Is.True);
        Assert.That(Lines(File.ReadAllText(GitignorePath)), Does.Contain($"/{ComposerFileName}"));
        Assert.That(result.Stderr, Does.Contain($"Added {ComposerFileName}"));
    }

    [Test]
    public async Task Connect_OtherCloudProjectId_CopiesOnlyOwnValues()
    {
        const string otherProjectId = "00000000-0000-0000-0000-000000000010";
        const string otherId = "umbraco-cloud-" + otherProjectId;
        WriteCsproj(otherId);
        StoreCredentials(new CloudCredentialsFile { ProjectId = otherProjectId, ApiKey = "old-key", PulledKeys = ["Pulled:Old", "UMBRACO_DEPLOY_API_SECRET"] });
        WriteSecrets(otherId, """{ "Pulled": { "Old": "old-s3cr3t" }, "UMBRACO_DEPLOY_API_SECRET": "old-s3cr3t", "Mine": "mine", "My": { "Nested": "value" } }""");
        string oldStore = File.ReadAllText(SecretsPath(otherId));
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(CsprojText(FixedId)));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["copiedValues"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(json["csprojUpdated"]!.GetValue<bool>(), Is.True);
        Assert.That(ReadSecrets(), Is.EquivalentTo(new Dictionary<string, string> { ["Mine"] = "mine", ["My:Nested"] = "value" }));
        Assert.That(File.ReadAllText(SecretsPath(otherId)), Is.EqualTo(oldStore), "the old store isn't changed");
        Assert.That(ReadCredentials(otherProjectId)!.ApiKey, Is.EqualTo("old-key"));
    }

    [Test]
    public async Task Connect_OtherId_CopiesTheValuesAndSaysSo()
    {
        WriteCsproj("8e3f9a52-random-id");
        WriteSecrets("8e3f9a52-random-id", """{ "Mine": "mine", "Shared": "old" }""");
        WriteSecrets(FixedId, """{ "Shared": "new" }""");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadSecrets(), Is.EquivalentTo(new Dictionary<string, string> { ["Mine"] = "mine", ["Shared"] = "new" }));
        Assert.That(result.Stdout, Does.Contain("Set UserSecretsId in Site.csproj. Commit it, so your team uses the same user secrets."));
        Assert.That(result.Stdout, Does.Contain("Copied 1 of your own values from the previous user secrets (8e3f9a52-random-id)."));
    }

    [Test]
    public async Task Connect_OtherIdIsInvalid_DoesNotCopyAndWarns()
    {
        WriteCsproj("..");

        // Where the ID would point, one folder above the user secrets of every project
        string outside = Path.Combine(_appData, "Microsoft", "secrets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, """{ "Outside": "s3cr3t" }""");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(CsprojText(FixedId)));
        Assert.That(result.Stderr, Does.Contain("warning").And.Contain("'..'"));
        Assert.That(JsonNode.Parse(result.Stdout)!["copiedValues"]!.GetValue<int>(), Is.Zero);
        Assert.That(File.Exists(SecretsPath(FixedId)), Is.False);
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task Connect_OldUserSecretsCorrupt_DoesNotCopyAndWarns()
    {
        WriteCsproj("old-id");
        WriteSecrets("old-id", """{ "Mine": s3cr3t""");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(CsprojText(FixedId)));
        Assert.That(result.Stderr, Does.Contain("warning").And.Contain("old-id").And.Not.Contain(SecretsPath("old-id")));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Connect_SavesTheKeyUsed(bool prompted)
    {
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, ApiKey = "old-key", PulledKeys = ["A"] });
        if (prompted)
        {
            _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
            _environment.IsInputRedirected = false;
            _environment.IsErrorRedirected = false;
            _prompter.Setup(x => x.AskSecretAsync("CI/CD API key:", It.IsAny<CancellationToken>())).ReturnsAsync(" new-key ");
        }
        else
        {
            _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "new-key";
        }

        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("new-key"));
        CloudCredentialsFile credentials = ReadCredentials()!;
        Assert.That(credentials.ApiKey, Is.EqualTo("new-key"));
        Assert.That(credentials.PulledKeys, Is.EqualTo(new[] { "A" }), "the pulled keys are kept");
        Assert.That(result.ToString(), Does.Not.Contain("new-key"));
    }

    [Test]
    public async Task Connect_NoPull_SkipsPull()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("skipped"));
        Assert.That(json["csprojUpdated"]!.GetValue<bool>(), Is.False);
        Assert.That(Names(json), Is.Empty);
        Assert.That(_handler.Requests.Single().Uri.AbsolutePath, Does.EndWith("/deployments"));
        Assert.That(File.Exists(SecretsPath(FixedId)), Is.False);
    }

    [Test]
    public async Task Connect_Interactive_AsksForTheProjectIdAndTheKeyWithoutEchoingIt()
    {
        WriteCsproj(null);
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter.Setup(x => x.AskAsync("Umbraco Cloud project ID:", string.Empty, It.IsAny<CancellationToken>())).ReturnsAsync(" 00000000-0000-0000-0000-000000000002 ");
        _prompter.Setup(x => x.AskSecretAsync("CI/CD API key:", It.IsAny<CancellationToken>())).ReturnsAsync("key-2");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadCredentials("00000000-0000-0000-0000-000000000002")!.ApiKey, Is.EqualTo("key-2"));
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(CsprojText("umbraco-cloud-00000000-0000-0000-0000-000000000002")));
        Assert.That(_handler.Requests.Single().Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("key-2"));
        Assert.That(result.Stdout, Does.Contain("umbraco cloud configuration pull"));
    }

    [Test]
    public async Task Connect_RunAgainInteractively_AsksForTheKeyAgainWithTheRepositoryProjectIdAsDefault()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, ApiKey = "old-key" });
        _prompter.Setup(x => x.AskAsync("Umbraco Cloud project ID:", ProjectId, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.Setup(x => x.AskSecretAsync("CI/CD API key:", It.IsAny<CancellationToken>())).ReturnsAsync("new-key");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("new-key"));
        Assert.That(ReadCredentials()!.ApiKey, Is.EqualTo("new-key"));
    }

    [Test]
    public async Task Connect_NonInteractive_ReusesTheRepositoryProjectIdAndTheSavedKey()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, ApiKey = "saved-key" });
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("saved-key"));
    }

    [Test]
    public async Task Connect_NonInteractive_FindsTheProjectIdInUmbracoCloudJson()
    {
        WriteCsproj(null);
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        File.WriteAllText(Path.Combine(_directory, "umbraco-cloud.json"), """{ "Deploy": { "Project": { "Id": "00000000-0000-0000-0000-000000000007" } } }""");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(ReadCredentials("00000000-0000-0000-0000-000000000007")!.ApiKey, Is.EqualTo("key-1"));
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(CsprojText("umbraco-cloud-00000000-0000-0000-0000-000000000007")));
    }

    [Test]
    public async Task Connect_ProjectIdOption_TakesPrecedence()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--project-id", "00000000-0000-0000-0000-000000000003", "--no-pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["projectId"]!.GetValue<string>(), Is.EqualTo("00000000-0000-0000-0000-000000000003"));
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(CsprojText("umbraco-cloud-00000000-0000-0000-0000-000000000003")));
        Assert.That(ReadCredentials("00000000-0000-0000-0000-000000000003")!.ApiKey, Is.EqualTo("key-1"));
        Assert.That(result.Stdout, Does.Not.Contain("key-1"));
    }

    [Test]
    public async Task Connect_NotAProjectId_IsUsageErrorWithoutAskingUmbracoCloud()
    {
        CliResult result = await RunAsync("cloud", "configuration", "connect", "--project-id", "project-1");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Connect_WithAnApiUrl_UsesItWithoutSavingIt()
    {
        _environment.Variables[ServiceRegistration.ApiUrlVariable] = "https://api.dev.test";
        _environment.Variables[DeploymentsCreateCommandHandler.DockerImageTagVariable] = "tag-from-environment";
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Select(request => request.Uri.Host), Is.All.EqualTo("api.dev.test"));
        foreach (string written in new[] { File.ReadAllText(SecretsPath(FixedId)), File.ReadAllText(CredentialsPath()) })
        {
            Assert.That(written, Does.Not.Contain("UMBRACO_CLOUD").And.Not.Contain("api.dev.test").And.Not.Contain("tag-from-environment"));
        }
    }

    [Test]
    public async Task Connect_NonInteractiveWithoutTheKey_ExplainsWhereToGetIt()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain(CloudCredentialsResolver.ApiKeyVariable).And.Contain("CI/CD Flow"));
        Assert.That(_handler.Requests, Is.Empty);
        Assert.That(File.Exists(CredentialsPath()), Is.False);
    }

    [Test]
    public async Task Connect_RejectedCredentials_SavesNothing()
    {
        WriteCsproj(null);
        string before = File.ReadAllText(Csproj);
        _handler.Respond(HttpStatusCode.Unauthorized);

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.Not.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("401"));
        Assert.That(File.Exists(CredentialsPath()), Is.False);
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(before));
    }

    [Test]
    public async Task Connect_NoProject_IsUsageErrorWithoutAskingUmbracoCloud()
    {
        File.Delete(Csproj);

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No Umbraco project was found.").And.Contain("Run the command in the directory of the Umbraco project, or point to its .csproj with --project."));
        Assert.That(_handler.Requests, Is.Empty);
        Assert.That(File.Exists(CredentialsPath()), Is.False);
    }

    [Test]
    public async Task Connect_DotUmbracoPointsOutsideTheDirectory_IsUsageErrorAndLeavesThatProjectUntouched()
    {
        string outside = Path.Combine(_root, "outside", "Site.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, CsprojText(null));
        File.WriteAllText(Path.Combine(_directory, ".umbraco"), "[project]\nbase = \"../outside\"\ncsproj = \"Site.csproj\"\n");

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain(outside));
        Assert.That(File.ReadAllText(outside), Is.EqualTo(CsprojText(null)));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Connect_FromTheRepositoryRoot_SetsUpTheOnlyProjectBelowIt()
    {
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        File.Delete(Csproj);
        string web = Path.Combine(_directory, "src", "Web", "Web.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(web)!);
        File.WriteAllText(web, CsprojText("8e3f9a52-random-id"));
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["project"]!.GetValue<string>(), Is.EqualTo(web));
        Assert.That(File.ReadAllText(web), Is.EqualTo(CsprojText(FixedId)));
    }

    [Test]
    public async Task Connect_SeveralProjectsBelowTheRepositoryRoot_IsUsageErrorNamingThemWithoutAskingUmbracoCloud()
    {
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        File.Delete(Csproj);
        foreach (string name in new[] { "Web", "Core" })
        {
            Directory.CreateDirectory(Path.Combine(_directory, "src", name));
            File.WriteAllText(Path.Combine(_directory, "src", name, $"{name}.csproj"), CsprojText(null));
        }

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain(Path.Combine("src", "Web", "Web.csproj")).And.Contain(Path.Combine("src", "Core", "Core.csproj")));
        Assert.That(result.Stderr, Does.Contain("Run the command in the directory of the Umbraco project."));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Connect_AfterCloudInitWithoutAGitRepository_SetsUpTheProjectBelow()
    {
        // 'umbraco new --cloud' puts the project in src/{Name} and doesn't create a git repository
        File.Delete(Csproj);
        string web = Path.Combine(_directory, "src", "Web", "Web.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(web)!);
        File.WriteAllText(web, CsprojText(null));
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["project"]!.GetValue<string>(), Is.EqualTo(web));
        Assert.That(File.ReadAllText(web), Is.EqualTo(CsprojText(FixedId)));
    }

    [TestCase("src/Web")]
    [TestCase("src/Web/Web.csproj")]
    public async Task Connect_ProjectOption_SetsUpThatProject(string project)
    {
        string web = Path.Combine(_directory, "src", "Web", "Web.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(web)!);
        File.WriteAllText(web, CsprojText(null));
        WriteCsproj(null);
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--project", project, "--no-pull", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["project"]!.GetValue<string>(), Is.EqualTo(web));
        Assert.That(File.ReadAllText(web), Is.EqualTo(CsprojText(FixedId)));
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(CsprojText(null)), "the project of the current directory is left alone");
        _prompter.VerifyNoOtherCalls();
    }

    [Test]
    public async Task Connect_ProjectOptionDoesNotExist_IsUsageErrorWithoutAskingUmbracoCloud()
    {
        CliResult result = await RunAsync("cloud", "configuration", "connect", "--project", "nope");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("'nope' does not exist."));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Connect_Interactive_ProjectFoundOutsideTheCurrentDirectory_AsksToConfirmIt()
    {
        File.Delete(Csproj);
        string web = Path.Combine(_directory, "src", "Web", "Web.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(web)!);
        File.WriteAllText(web, CsprojText(null));
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter.Setup(x => x.ConfirmAsync($"Set the UserSecretsId on {Path.Combine("src", "Web", "Web.csproj")}?", true, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(web), Is.EqualTo(CsprojText(FixedId)));
        _prompter.Verify(x => x.ConfirmAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Connect_Interactive_ConfirmationDeclined_SetsUpNothing()
    {
        File.Delete(Csproj);
        string web = Path.Combine(_directory, "src", "Web", "Web.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(web)!);
        File.WriteAllText(web, CsprojText(null));
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter.Setup(x => x.ConfirmAsync(It.IsAny<string>(), true, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--project"));
        Assert.That(File.ReadAllText(web), Is.EqualTo(CsprojText(null)));
        Assert.That(_handler.Requests, Is.Empty);
        Assert.That(File.Exists(CredentialsPath()), Is.False);
    }

    [Test]
    public async Task Connect_NonInteractive_ProjectFoundOutsideTheCurrentDirectory_TakesItWithoutAsking()
    {
        File.Delete(Csproj);
        string web = Path.Combine(_directory, "src", "Web", "Web.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(web)!);
        File.WriteAllText(web, CsprojText(null));
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull", "--non-interactive");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(web), Is.EqualTo(CsprojText(FixedId)));
        _prompter.VerifyNoOtherCalls();
    }

    [Test]
    public async Task Connect_InteractiveWithoutAProject_FailsBeforeAsking()
    {
        File.Delete(Csproj);
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No Umbraco project was found."));
        _prompter.VerifyNoOtherCalls();
    }

    [Test]
    public async Task Connect_Interactive_TheProjectWithoutAFixedId_DoesNotDefaultToAnotherProjectsId()
    {
        // The project of the current directory has no fixed ID; another one below the repository root has one
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        WriteCsproj(null);
        string other = Path.Combine(_directory, "other", "Other.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, CsprojText("umbraco-cloud-00000000-0000-0000-0000-000000000009"));
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter.Setup(x => x.AskAsync("Umbraco Cloud project ID:", string.Empty, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.Setup(x => x.AskSecretAsync("CI/CD API key:", It.IsAny<CancellationToken>())).ReturnsAsync("key-2");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--no-pull");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Csproj), Is.EqualTo(CsprojText(FixedId)));
    }

    [Test]
    public async Task Connect_InvalidCsproj_IsUsageErrorNamingTheFile()
    {
        File.WriteAllText(Csproj, "<Project><PropertyGroup>s3cr3t</Project>");
        _handler.Respond(HttpStatusCode.OK, NoDeployments);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "--verbose");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain(Csproj));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
        Assert.That(File.Exists(CredentialsPath()), Is.False);
    }

    [Test]
    public async Task Connect_EndpointNotAvailable_KeepsTheCredentialsAndWarns()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.NotFound);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["configuration"]!.GetValue<string>(), Is.EqualTo("failed"));
        Assert.That(ReadCredentials()!.ApiKey, Is.EqualTo("key-1"));
        Assert.That(result.Stderr, Does.Contain("Couldn't pull the configuration").And.Contain("umbraco cloud configuration pull"));
    }

    [Test]
    public async Task Connect_PullsTheDefaultEnvironment()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "connect", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        RecordedRequest pull = _handler.Requests.Last();
        Assert.That(pull.Uri.AbsolutePath, Is.EqualTo($"/v2/projects/{ProjectId}/configuration"));
        Assert.That(pull.Uri.Query, Is.Empty);
        Assert.That(JsonNode.Parse(result.Stdout)!["environment"]!.GetValue<string>(), Is.EqualTo("development"));
    }

    [Test]
    public async Task Connect_ListsEachNameOnItsOwnLine()
    {
        WriteCsproj(null);
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Lines(result.Stdout), Is.SupersetOf(new[]
        {
            $"Saved the CI/CD API key of Umbraco Cloud project {ProjectId} to {CredentialsPath()}.",
            "  Set UserSecretsId in Site.csproj. Commit it, so your team uses the same user secrets.",
            $"  Wrote 2 configuration values from the development environment to the user secrets of Site.csproj ({FixedId}):",
            "    - UMBRACO_DEPLOY_API_SECRET",
            "    - Umbraco:CMS:Identity:ClientSecret",
        }));
        Assert.That(Lines(result.Stdout.TrimEnd())[^1].Trim(), Is.EqualTo("The site reads them when it runs in Development."));
    }

    [Test]
    public async Task Connect_NoConfiguration_NamesTheEnvironment()
    {
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, """{ "environmentAlias": "development", "environmentVariables": [] }""");

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("Umbraco Cloud has no configuration for this project from the development environment."));
    }

    [Test]
    public async Task Connect_RunAgain_SaysWhichValuesOfThePreviousPullWereRemoved()
    {
        StoreCredentials(new CloudCredentialsFile { ProjectId = ProjectId, ApiKey = "key-1", PulledKeys = ["A"] });
        WriteSecrets(FixedId, """{ "A": "old-a" }""");
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values);

        CliResult result = await RunAsync("cloud", "configuration", "connect");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Lines(result.Stdout), Is.SupersetOf(new[]
        {
            "  Removed 1 value of the previous pull that Umbraco Cloud no longer has:",
            "    - A",
        }));
    }

    [Test]
    public async Task Json_NeverContainsValuesOrKey()
    {
        WriteCsproj(null);
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "s3cr3t-key";
        _handler.Respond(HttpStatusCode.OK, NoDeployments).Respond(HttpStatusCode.OK, Values).Respond(HttpStatusCode.OK, Values);

        CliResult init = await RunAsync("cloud", "configuration", "connect", "-o", "json");
        CliResult pull = await RunAsync("cloud", "configuration", "pull", "-o", "json");

        Assert.That(init.ExitCode, Is.EqualTo(ExitCodes.Success), init.ToString());
        Assert.That(pull.ExitCode, Is.EqualTo(ExitCodes.Success), pull.ToString());
        Assert.That(JsonNode.Parse(init.Stdout)!.AsObject().Select(property => property.Key), Is.EquivalentTo(new[]
        {
            "project", "projectId", "userSecretsId", "secretsFile", "credentialsFile", "csprojUpdated", "copiedValues", "configuration", "environment", "names", "removed",
        }));
        Assert.That(JsonNode.Parse(pull.Stdout)!.AsObject().Select(property => property.Key), Is.EquivalentTo(new[] { "project", "userSecretsId", "secretsFile", "environment", "names", "removed" }));
        Assert.That(init.ToString() + pull, Does.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task Secrets_NoLongerExists()
    {
        CliResult result = await RunAsync("cloud", "secrets", "pull");

        Assert.That(result.ExitCode, Is.Not.EqualTo(ExitCodes.Success));
        Assert.That(_handler.Requests, Is.Empty);
    }

    private static string[] Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static IEnumerable<string> Names(JsonNode json) => json["names"]!.AsArray().Select(name => name!.GetValue<string>());

    private static string CsprojText(string? userSecretsId)
        => "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n"
            + (userSecretsId is null ? string.Empty : $"    <UserSecretsId>{userSecretsId}</UserSecretsId>\n")
            + "    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";

    private void WriteCsproj(string? userSecretsId) => File.WriteAllText(Csproj, CsprojText(userSecretsId));

    private string SecretsPath(string userSecretsId) => Path.Combine(_appData, "Microsoft", "UserSecrets", userSecretsId, "secrets.json");

    private void WriteSecrets(string userSecretsId, string json)
    {
        string path = SecretsPath(userSecretsId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
    }

    private IReadOnlyDictionary<string, string> ReadSecrets() => UserSecretsFile.Load(SecretsPath(FixedId)).Flatten();

    private string CredentialsPath(string projectId = ProjectId) => new CloudCredentialsStore(_environment.DataDirectory).PathFor(projectId);

    private void StoreCredentials(CloudCredentialsFile file) => new CloudCredentialsStore(_environment.DataDirectory).Write(file);

    private CloudCredentialsFile? ReadCredentials(string projectId = ProjectId) => new CloudCredentialsStore(_environment.DataDirectory).Read(projectId);

    private Task<CliResult> RunAsync(params string[] args)
        => CliRunner.RunAsync(
            _environment,
            services =>
            {
                services.AddSingleton(_prompter.Object);
                services.AddHttpClient<ICloudApiClient, CloudApiClient>().ConfigurePrimaryHttpMessageHandler(() => _handler);
            },
            args);
}
