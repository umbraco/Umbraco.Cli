using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Deployments;
using Umbraco.Cli.Cloud.Readiness;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class CloudCommandsTests
{
    /// <summary>
    /// The environments of a project with Git deployments, as returned by <c>GET /v2/projects/{projectId}/environments</c> (shortened).
    /// </summary>
    private const string GitEnvironments = """
        {
          "projectId": "00000000-0000-0000-0000-000000000001",
          "deploymentType": "GitDeployment",
          "environments": [{ "id": "e0000000-0000-0000-0000-000000000001", "alias": "live", "displayName": "Live", "type": "Mainline", "nextEnvironmentId": null, "canTarget": true, "lastCicdDeployment": null }]
        }
        """;

    private FakeEnvironment _environment = null!;
    private FakeHttpMessageHandler _handler = null!;
    private Mock<IGit> _git = null!;
    private FakeTimeProvider? _timeProvider;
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
        _timeProvider = null;
    }

    [TearDown]
    public void TearDown()
    {
        _handler.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public async Task ArtifactsCreate_File_WritesArtifactAsJson()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-1", "fileName": "site.zip", "fileSize": 3 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", zip, "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["artifactId"]!.GetValue<string>(), Is.EqualTo("a-1"));
        Assert.That(_handler.Requests[0].Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("key-1"));
        Assert.That(_handler.Requests[1].Uri.Host, Is.EqualTo("storage.test"));
        Assert.That(_handler.Requests[1].Headers.Keys, Has.None.EqualTo(CloudApiClient.ApiKeyHeaderName), "the API key is never sent to storage");
        Assert.That(_handler.Requests[2].Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("key-1"));
    }

    [Test]
    public async Task ArtifactsCreate_RelativeFile_IsTakenFromTheCurrentDirectory()
    {
        // Not the test process's directory, which a path resolved without the current directory would use
        string current = Path.Combine(_directory, "work");
        Directory.CreateDirectory(Path.Combine(current, "out"));
        await File.WriteAllTextAsync(Path.Combine(current, "out", "site.zip"), "relative zip");
        _environment.CurrentDirectory = current;
        RespondToUpload("""{ "artifactId": "a-1", "fileName": "site.zip", "fileSize": 12 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", Path.Combine("out", "site.zip"), "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests[1].Uri.Host, Is.EqualTo("storage.test"));
        Assert.That(_handler.Requests[1].BodyText, Is.EqualTo("relative zip"));
    }

    [Test]
    public async Task ArtifactsCreate_NeverShowsTheUploadUrl()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 3 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", zip, "--verbose");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t-signature").And.Not.Contain("storage.test"));
    }

    [Test]
    public async Task ArtifactsCreate_ProjectIdOptionOverridesTheEnvironmentVariable()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 3 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", zip, "--project-id", "00000000-0000-0000-0000-000000000002");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Artifact a-1 uploaded (3 B)."));
        Assert.That(_handler.Requests[0].Uri.AbsolutePath, Is.EqualTo("/v3/projects/00000000-0000-0000-0000-000000000002/deployments/artifacts/upload-url"));
        Assert.That(_handler.Requests[2].Uri.AbsolutePath, Is.EqualTo("/v3/projects/00000000-0000-0000-0000-000000000002/deployments/artifacts/a-1/complete"));
        Assert.That(_handler.Requests[0].Headers[CloudApiClient.ApiKeyHeaderName], Is.EqualTo("key-1"));
    }

    [Test]
    public async Task ArtifactsCreate_DescriptionAndVersion_AreSentAndShown()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 3, "description": "Build 42", "version": "42" }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", zip, "--description", "Build 42", "--version", "42");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Artifact a-1 uploaded (3 B, version 42): \"Build 42\"."));
        JsonNode body = JsonNode.Parse(_handler.Requests[0].BodyText)!;
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("Build 42"));
        Assert.That(body["version"]!.GetValue<string>(), Is.EqualTo("42"));
    }

    [Test]
    public async Task ArtifactsCreate_VersionOption_IsTheArtifactVersionNotTheToolVersion()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 3, "version": "42" }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", zip, "--version", "42");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Artifact a-1 uploaded (3 B, version 42)."));
        JsonObject body = JsonNode.Parse(_handler.Requests[0].BodyText)!.AsObject();
        Assert.That(body["version"]!.GetValue<string>(), Is.EqualTo("42"));
        Assert.That(body.ContainsKey("description"), Is.False);
    }

    [Test]
    public async Task ArtifactsCreate_DescriptionOnly_IsShownWithoutAVersion()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 3, "description": "Hotfix" }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", zip, "--description", "Hotfix");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Artifact a-1 uploaded (3 B): \"Hotfix\"."));
    }

    [Test]
    public async Task ArtifactsCreate_DescriptionWithLineBreaksAndControlCharacters_IsShownOnOneLine()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 3, "description": " Line one\r\n\tLine two\u001b[31m ", "version": "4\n2" }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", zip, "--description", "Hotfix");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Artifact a-1 uploaded (3 B, version 4 2): \"Line one Line two [31m\"."));
    }

    [Test]
    public async Task DeploymentsCreate_FileWithDescriptionAndVersion_SendsThemWithTheUpload()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 3, "description": "Build 42", "version": "42" }""")
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Pending" }""");

        CliResult result = await RunAsync(
            "cloud", "deployments", "create", "--file", zip, "--description", "Build 42", "--version", "42", "--environment", "dev", "--no-wait");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode body = JsonNode.Parse(_handler.Requests[0].BodyText)!;
        Assert.That(body["description"]!.GetValue<string>(), Is.EqualTo("Build 42"));
        Assert.That(body["version"]!.GetValue<string>(), Is.EqualTo("42"));
        Assert.That(result.Stderr, Does.Contain("Artifact a-1 uploaded (version 42): \"Build 42\"."));
    }

    [TestCase("--description", "Build 42")]
    [TestCase("--version", "42")]
    [TestCase("--type", "git")]
    public async Task DeploymentsCreate_UploadOptionWithArtifactId_ReturnsUsageExitCode(string option, string value)
    {
        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", option, value, "--environment", "dev");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"{option} can't be used with --artifact-id."));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ArtifactsCreate_ApiKeyOption_DoesNotExist()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", zip, "--api-key", "key-2");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ArtifactsCreate_MissingApiKeyVariable_ExplainsWhereToGetIt()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ApiKeyVariable);
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", zip);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain(CloudCredentialsResolver.ApiKeyVariable).And.Contain("CI/CD Flow"));
    }

    [Test]
    public async Task ArtifactsCreate_NotAZip_ReturnsUsageExitCode()
    {
        string file = Path.Combine(_directory, "site.tar");
        await File.WriteAllTextAsync(file, "tar");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", file);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ArtifactsCreate_SourceWithoutDotUmbraco_WarnsButUploads()
    {
        string source = Path.Combine(_directory, "src");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "Site.csproj"), "<Project />");
        _git.Setup(x => x.ListFilesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(["Site.csproj"]);
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 100 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--path", source);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("warning: The source code has no .umbraco file"));
    }

    [Test]
    public async Task DeploymentsCreate_SourceWithoutDotUmbraco_FailsBeforeUploading()
    {
        string source = Path.Combine(_directory, "src");
        Directory.CreateDirectory(source);
        await File.WriteAllTextAsync(Path.Combine(source, "Site.csproj"), "<Project />");
        _git.Setup(x => x.ListFilesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(["Site.csproj"]);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--path", source, "--environment", "dev");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--skip-preserve-umbraco-cloud-json"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ArtifactsCreate_PublishedOutput_UsesTheProjectIdFromUmbracoCloudJson()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        string publish = Directory.CreateDirectory(Path.Combine(_directory, "publish")).FullName;
        await File.WriteAllTextAsync(Path.Combine(publish, "Umbraco.Core.dll"), "dll");
        await File.WriteAllTextAsync(Path.Combine(publish, "umbraco-cloud.json"), """{ "Deploy": { "Project": { "Id": "00000000-0000-0000-0000-000000000005" } } }""");
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 100 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--path", publish);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests[0].Uri.AbsolutePath, Is.EqualTo("/v3/projects/00000000-0000-0000-0000-000000000005/deployments/artifacts/upload-url"));
    }

    [Test]
    public async Task ArtifactsCreate_TypeGitOnPublishedOutput_ZipsAGitDeployment()
    {
        string publish = Directory.CreateDirectory(Path.Combine(_directory, "publish")).FullName;
        await File.WriteAllTextAsync(Path.Combine(publish, "Umbraco.Core.dll"), "dll");
        _git.Setup(x => x.ListFilesAsync(publish, It.IsAny<CancellationToken>())).ReturnsAsync(["Umbraco.Core.dll"]);
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 100 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--path", publish, "--type", "git");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("for a Git deployment (source code)"));
    }

    [Test]
    public async Task ArtifactsCreate_TypeArtifactOnSourceCode_ZipsAnArtifactDeployment()
    {
        string repository = CreateRepository(dotUmbraco: true);
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 100 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "create", "--path", repository, "--type", "artifact");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("for an Artifact deployment (published output)"));
    }

    [Test]
    public async Task ArtifactsCreate_SourceCode_UsesTheProjectIdFromTheProjectOfDotUmbracoUnlessGiven()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        string project = Directory.CreateDirectory(Path.Combine(_directory, "repo", "src", "Site")).FullName;
        await File.WriteAllTextAsync(Path.Combine(_directory, "repo", ".umbraco"), DotUmbracoFile.Create("src/Site", "Site.csproj"));
        await File.WriteAllTextAsync(Path.Combine(project, "Site.csproj"), "<Project />");
        await File.WriteAllTextAsync(Path.Combine(project, "umbraco-cloud.json"), """{ "Deploy": { "Project": { "Id": "00000000-0000-0000-0000-000000000009" } } }""");
        _git.Setup(x => x.ListFilesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync([".umbraco", "src/Site/Site.csproj", "src/Site/umbraco-cloud.json"]);
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 100 }""");
        RespondToUpload("""{ "artifactId": "a-2", "fileSize": 100 }""", artifactId: "a-2");

        CliResult fromOption = await RunAsync("cloud", "artifacts", "create", "--path", Path.Combine(_directory, "repo"), "--project-id", "00000000-0000-0000-0000-000000000011");
        CliResult fromFile = await RunAsync("cloud", "artifacts", "create", "--path", Path.Combine(_directory, "repo"));

        Assert.That(fromOption.ExitCode, Is.EqualTo(ExitCodes.Success), fromOption.ToString());
        Assert.That(fromFile.ExitCode, Is.EqualTo(ExitCodes.Success), fromFile.ToString());
        Assert.That(_handler.Requests.Select(request => request.Uri.AbsolutePath).Where(path => path.EndsWith("/upload-url", StringComparison.Ordinal)), Is.EqualTo(new[]
        {
            "/v3/projects/00000000-0000-0000-0000-000000000011/deployments/artifacts/upload-url",
            "/v3/projects/00000000-0000-0000-0000-000000000009/deployments/artifacts/upload-url",
        }));
    }

    [Test]
    public async Task DeploymentsCreate_PathWithoutProjectId_ReturnsUsageExitCodeWithHint()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        string publish = Directory.CreateDirectory(Path.Combine(_directory, "publish")).FullName;
        await File.WriteAllTextAsync(Path.Combine(publish, "Umbraco.Core.dll"), "dll");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--path", publish, "--environment", "dev");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"set Deploy:Project:Id in '{publish}'"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task DeploymentsCreate_ArtifactIdWithConfig_UsesTheProjectIdFromTheFile()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        string file = Path.Combine(_directory, "umbraco-cloud.json");
        await File.WriteAllTextAsync(file, """{ "Deploy": { "Project": { "Id": "00000000-0000-0000-0000-000000000004" } } }""");
        _handler.Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Completed" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "--environment", "live", "--config", file, "--no-wait");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000004/deployments"));
    }

    [Test]
    public async Task DeploymentsStatus_ConfigFolder_UsesTheProjectIdFromItsUmbracoCloudJson()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        await File.WriteAllTextAsync(Path.Combine(_directory, "umbraco-cloud.json"), """{ "Deploy": { "Project": { "Id": "00000000-0000-0000-0000-000000000006" } } }""");
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Completed" }""");

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001", "--config", _directory);
        CliResult missing = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001", "--config", Path.Combine(_directory, "missing.json"));

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000006/deployments/d0000000-0000-0000-0000-000000000001"));
        Assert.That(missing.ExitCode, Is.EqualTo(ExitCodes.Usage), missing.ToString());
    }

    [Test]
    public async Task DeploymentsCreate_ArtifactId_StartsDeploymentAndWaitsUntilCompleted()
    {
        _git.Setup(x => x.GetHeadSubjectAsync(_directory, It.IsAny<CancellationToken>())).ReturnsAsync("Add the header");
        _handler
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "stage", "deploymentState": "Pending" }""")
            .Respond(HttpStatusCode.OK, """
                {
                  "deploymentId": "d0000000-0000-0000-0000-000000000001",
                  "environmentAlias": "stage",
                  "deploymentState": "Completed",
                  "createdUtc": "2026-09-30T12:00:00Z",
                  "completedUtc": "2026-09-30T12:06:12Z",
                  "deploymentStatusMessages": [ { "message": "Done", "timestampUtc": "2026-09-30T12:06:12Z" } ]
                }
                """);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "--environment", "stage", "--no-build-and-restore");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Deployment d0000000-0000-0000-0000-000000000001 to stage: Completed in 6m 12s."));
        Assert.That(result.Stderr, Does.Contain("Done"));
        JsonNode body = JsonNode.Parse(_handler.Requests[0].BodyText)!;
        Assert.That(body["commitMessage"]!.GetValue<string>(), Is.EqualTo("Add the header"));
        Assert.That(body["noBuildAndRestore"]!.GetValue<bool>(), Is.True);
        Assert.That(_handler.Requests[1].Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/deployments/d0000000-0000-0000-0000-000000000001"));
        Assert.That(_handler.Requests.Select(request => request.Uri.AbsolutePath), Has.None.EndsWith("/environments"));
    }

    [Test]
    public async Task DeploymentsCreate_Failed_ReturnsDeploymentFailedExitCode()
    {
        _handler
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Queued" }""")
            .Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Failed" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "--environment", "stage", "-m", "Try", "--verbose");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.DeploymentFailed), result.ToString());
        Assert.That(result.Stderr, Does.Contain("error: Deployment d0000000-0000-0000-0000-000000000001 failed."));
    }

    [Test]
    public async Task DeploymentsCreate_NoWait_ReturnsAfterStarting()
    {
        _handler.Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Pending" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "--environment", "stage", "--no-wait", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["deploymentState"]!.GetValue<string>(), Is.EqualTo("Pending"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
        _git.Verify(x => x.GetHeadSubjectAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task DeploymentsCreate_DockerImageTagVariable_IsSentWithTheDeployment()
    {
        _environment.Variables[DeploymentsCreateCommandHandler.DockerImageTagVariable] = " 17.1.0-rc ";
        _handler.Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Pending" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "--environment", "stage", "--no-wait");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode body = JsonNode.Parse(_handler.Requests.Single().BodyText)!;
        Assert.That(body["dockerImageTag"]!.GetValue<string>(), Is.EqualTo("17.1.0-rc"));
        Assert.That(result.Stderr, Does.Contain($"Using Docker image tag 17.1.0-rc from {DeploymentsCreateCommandHandler.DockerImageTagVariable}."));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public async Task DeploymentsCreate_WithoutDockerImageTag_LeavesItOut(string? value)
    {
        if (value is not null)
        {
            _environment.Variables[DeploymentsCreateCommandHandler.DockerImageTagVariable] = value;
        }

        _handler.Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Pending" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "--environment", "stage", "--no-wait");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonObject body = JsonNode.Parse(_handler.Requests.Single().BodyText)!.AsObject();
        Assert.That(body.ContainsKey("dockerImageTag"), Is.False);
        Assert.That(result.Stderr, Does.Not.Contain("Docker image tag"));
    }

    [Test]
    public async Task DeploymentsCreate_File_UploadsFirstAndIncludesArtifactIdInJson()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-9", "fileSize": 3 }""", artifactId: "a-9")
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Pending" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--file", zip, "--environment", "dev", "--no-wait", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["artifactId"]!.GetValue<string>(), Is.EqualTo("a-9"));
        Assert.That(result.Stderr, Does.Contain("Artifact a-9 uploaded."));
        Assert.That(JsonNode.Parse(_handler.Requests[3].BodyText)!["artifactId"]!.GetValue<string>(), Is.EqualTo("a-9"));
        Assert.That(JsonNode.Parse(_handler.Requests[3].BodyText)!["commitMessage"]!.GetValue<string>(), Is.EqualTo(DeploymentsCreateCommandHandler.DefaultCommitMessage));
    }

    [Test]
    public async Task DeploymentsCreate_File_TextResultIncludesTheArtifactId()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-9", "fileSize": 3 }""", artifactId: "a-9")
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "dev", "deploymentState": "Pending" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--file", zip, "--environment", "dev", "--no-wait");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Deployment d0000000-0000-0000-0000-000000000001 of artifact a-9 to dev: Pending."));
    }

    [TestCase("--artifact-id", "a-1", "--file", "x.zip")]
    [TestCase("--file", "x.zip", "--path", ".")]
    public async Task DeploymentsCreate_SeveralSources_ReturnsUsageExitCode(params string[] sourceArguments)
    {
        CliResult result = await RunAsync(["cloud", "deployments", "create", "--environment", "dev", .. sourceArguments]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Specify only one of --artifact-id, --file or --path."));
    }

    [Test]
    public async Task DeploymentsCreate_NoSourceInAGitDeploymentRepository_ReturnsUsageExitCode()
    {
        _environment.CurrentDirectory = CreateRepository(dotUmbraco: true);

        CliResult result = await RunAsync("cloud", "deployments", "create", "-e", "dev");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Specify one of --artifact-id, --file or --path."));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ArtifactsCreate_NoSourceInAGitDeploymentRepository_ReturnsUsageExitCode()
    {
        _environment.CurrentDirectory = CreateRepository(dotUmbraco: true);

        CliResult result = await RunAsync("cloud", "artifacts", "create");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Specify one of --file or --path."));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [TestCase("cloud", "artifacts", "create", "--path", "")]
    [TestCase("cloud", "artifacts", "create", "--path", "   ")]
    [TestCase("cloud", "artifacts", "create", "--file", "")]
    [TestCase("cloud", "deployments", "create", "-e", "dev", "--path", "")]
    [TestCase("cloud", "deployments", "create", "-e", "dev", "--artifact-id", "")]
    public async Task Create_EmptySource_ReturnsUsageExitCodeWithoutUploading(params string[] args)
    {
        _environment.CurrentDirectory = CreateRepository(dotUmbraco: true);

        CliResult result = await RunAsync(args);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("can't be empty"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ArtifactsCreate_FileAndPath_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", "x.zip", "--path", ".");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Specify only one of --file or --path."));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task DeploymentsCreate_DotPathAtTheRepositoryRoot_UploadsAGitDeploymentWithTheProjectIdOfItsProject()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        string repository = CreateRepository(dotUmbraco: true);
        _environment.CurrentDirectory = repository;
        _git.Setup(x => x.ListFilesAsync(repository, It.IsAny<CancellationToken>())).ReturnsAsync([".umbraco", "src/Site/Site.csproj", "src/Site/umbraco-cloud.json"]);
        RespondToUpload("""{ "artifactId": "a-1", "fileSize": 100 }""")
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "dev", "deploymentState": "Pending" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--path", ".", "-e", "dev", "-m", "m", "--no-wait");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"Zipping '{repository}' for a Git deployment"));
        Assert.That(_handler.Requests[0].Uri.AbsolutePath, Is.EqualTo("/v3/projects/00000000-0000-0000-0000-000000000008/deployments/artifacts/upload-url"));
    }

    [Test]
    public async Task ArtifactsCreate_TypeWithFile_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("cloud", "artifacts", "create", "--file", "x.zip", "--type", "git");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--type can't be used with --file."));
    }

    [Test]
    public async Task DeploymentsStatus_FromTheRootOfAnArtifactDeploymentRepository_FindsTheProjectId()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        string repository = CreateRepository(dotUmbraco: false);

        // Published output has a copy of umbraco-cloud.json, but no project file
        string publish = Directory.CreateDirectory(Path.Combine(repository, "publish")).FullName;
        File.Copy(Path.Combine(repository, "src", "Site", "umbraco-cloud.json"), Path.Combine(publish, "umbraco-cloud.json"));
        _environment.CurrentDirectory = repository;
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Completed" }""");

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000008/deployments/d0000000-0000-0000-0000-000000000001"));
    }

    [Test]
    public async Task DeploymentsStatus_SeveralUmbracoProjectsInTheRepository_AsksToChoose()
    {
        _environment.Variables.Remove(CloudCredentialsResolver.ProjectIdVariable);
        string repository = CreateRepository(dotUmbraco: false);
        string other = Directory.CreateDirectory(Path.Combine(repository, "src", "Other")).FullName;
        await File.WriteAllTextAsync(Path.Combine(other, "Other.csproj"), "<Project />");
        await File.WriteAllTextAsync(Path.Combine(other, "umbraco-cloud.json"), """{ "Deploy": { "Project": { "Id": "00000000-0000-0000-0000-000000000013" } } }""");
        _environment.CurrentDirectory = repository;

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Several Umbraco projects"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [TestCase(null, "/v2/projects/00000000-0000-0000-0000-000000000001/deployments?includeActive=true&includenulldeployments=true&skip=0&take=1")]
    [TestCase("live", "/v2/projects/00000000-0000-0000-0000-000000000001/deployments?includeActive=true&includenulldeployments=true&skip=0&take=1&targetEnvironmentAlias=live")]
    public async Task DeploymentsStatus_NoDeploymentId_ShowsTheLatestDeployment(string? environment, string listPath)
    {
        _handler
            .Respond(HttpStatusCode.OK, """{ "projectId": "00000000-0000-0000-0000-000000000001", "data": [{ "id": "d0000000-0000-0000-0000-000000000009", "state": "Completed" }], "totalItems": 3 }""")
            .Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000009", "deploymentState": "Completed" }""");

        CliResult result = await RunAsync(["cloud", "deployments", "status", .. environment is null ? Array.Empty<string>() : ["-e", environment]]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Deployment d0000000-0000-0000-0000-000000000009: Completed."));
        Assert.That(_handler.Requests.Select(request => request.Uri.PathAndQuery), Is.EqualTo(new[] { listPath, "/v2/projects/00000000-0000-0000-0000-000000000001/deployments/d0000000-0000-0000-0000-000000000009" }));
    }

    [Test]
    public async Task DeploymentsStatus_NoDeploymentIdWithoutDeployments_Fails()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "projectId": "00000000-0000-0000-0000-000000000001", "data": [], "totalItems": 0 }""");

        CliResult result = await RunAsync("cloud", "deployments", "status");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Umbraco Cloud has no deployments for this project."));

        // Without --environment there's no alias to check
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DeploymentsStatus_DeploymentIdWithEnvironment_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001", "-e", "live");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task DeploymentsCreate_InvalidTimeout_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "--environment", "dev", "--timeout", "soon");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("'soon' is not a valid duration"));
    }

    [Test]
    public async Task DeploymentsCreate_Slot_StopsWhenTheDeploymentAwaitsASwap()
    {
        _handler
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "Pending" }""")
            .Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "AwaitingSwap" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "-m", "m", "--slot", "--max-swap-wait", "90m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Deployment d0000000-0000-0000-0000-000000000001 to live: AwaitingSwap."));
        Assert.That(result.Stderr, Does.Contain("umbraco cloud deployments swap -e live").And.Contain("umbraco cloud deployments reject -e live"));
        JsonNode body = JsonNode.Parse(_handler.Requests[0].BodyText)!;
        Assert.That(body["deployToSlot"]!.GetValue<bool>(), Is.True);
        Assert.That(body["maxSlotSwapWaitTimeMinutes"]!.GetValue<int>(), Is.EqualTo(90));
    }

    [Test]
    public async Task DeploymentsCreate_Slot_CompletedInProduction_ExitsWithError()
    {
        _handler
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "Pending" }""")
            .Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "Completed" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "-m", "m", "--slot");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Deployment d0000000-0000-0000-0000-000000000001 to live: Completed."));
        Assert.That(result.Stderr, Does.Contain("went to production instead of the deployment slot"));
    }

    [Test]
    public async Task DeploymentsCreate_Slot_Failed_ReturnsDeploymentFailedExitCode()
    {
        _handler
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "Pending" }""")
            .Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "Failed" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "-m", "m", "--slot");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.DeploymentFailed), result.ToString());
    }

    [Test]
    public async Task DeploymentsCreate_MaxSwapWaitWithoutSlot_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "--max-swap-wait", "90m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--max-swap-wait"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [TestCase("30s")]
    [TestCase("25h")]
    [TestCase("90m30s")]
    [TestCase("soon")]
    public async Task DeploymentsCreate_MaxSwapWaitOutOfRange_ReturnsUsageExitCode(string maxSwapWait)
    {
        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "--slot", "--max-swap-wait", maxSwapWait);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"'{maxSwapWait}'"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task DeploymentsStatus_Wait_StopsAtAwaitingSwap()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "AwaitingSwap" }""");

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001", "--wait");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Does.EndWith(": AwaitingSwap."));
        Assert.That(result.Stderr, Does.Contain("umbraco cloud deployments swap -e live"));
    }

    [Test]
    public async Task DeploymentsCreate_Slot_ShowsWhereToCheckItAndWhenItExpires()
    {
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));
        _timeProvider.SetLocalTimeZone(TimeZoneInfo.Utc);
        _handler
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "Pending" }""")
            .Respond(HttpStatusCode.OK, """
                {
                  "deploymentId": "d0000000-0000-0000-0000-000000000001",
                  "environmentAlias": "live",
                  "deploymentState": "AwaitingSwap",
                  "createdUtc": "2026-11-20T12:00:00Z",
                  "slotUrl": "https://slot.example",
                  "swapExpiresUtc": "2026-11-20T14:00:00Z"
                }
                """);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "-m", "m", "--slot");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("Check it at: https://slot.example"));
        Assert.That(result.Stdout, Does.Contain("Expires:     2026-11-20 14:00 (in 2h)"));
    }

    [Test]
    public async Task DeploymentsStatus_AwaitingSwap_PastExpiry_SaysItHasExpired()
    {
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 14, 3, 0, TimeSpan.Zero));
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "AwaitingSwap", "swapExpiresUtc": "2026-11-20T14:00:00Z" }""");

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("(expired)"));
        Assert.That(result.Stdout, Does.Not.Contain("in -"));
    }

    [Test]
    public async Task DeploymentsStatus_SwapUnderway_SaysItIsBeingSwapped()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "AwaitingSwap", "swapRequested": true }""");

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain(": AwaitingSwap (being swapped into production)."));
        Assert.That(result.Stderr, Does.Not.Contain("swap -e"));
    }

    [Test]
    public async Task DeploymentsStatus_FailedWithReason_DescribesWhatProductionRuns()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "Failed", "failureReason": "SwapRollbackFailed" }""");

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.DeploymentFailed), result.ToString());
        Assert.That(result.Stdout, Does.Contain(SlotFailureReasons.Describe(SlotFailureReasons.SwapRollbackFailed)));
    }

    [Test]
    public async Task DeploymentsCreate_File_JsonKeepsTheUploadedArtifactId()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-9", "fileSize": 3 }""", artifactId: "a-9")
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Pending", "artifactId": "a-other" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--file", zip, "--environment", "dev", "--no-wait", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["artifactId"]!.GetValue<string>(), Is.EqualTo("a-9"));
    }

    [Test]
    public async Task DeploymentsCreate_ArtifactId_JsonIncludesTheArtifactIdFromTheApi()
    {
        _handler.Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Pending", "artifactId": "a-1", "commitMessage": "m" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "dev", "-m", "m", "--no-wait", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["artifactId"]!.GetValue<string>(), Is.EqualTo("a-1"));
        Assert.That(json["commitMessage"]!.GetValue<string>(), Is.EqualTo("m"));
    }

    [Test]
    public async Task DeploymentsCreate_ConflictWithADeploymentAwaitingASwap_HintsAtSwapOrReject()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "A deployment is awaiting a swap." }""")
            .Respond(HttpStatusCode.OK, """{ "data": [{ "id": "d0000000-0000-0000-0000-000000000009" }] }""")
            .Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000009", "environmentAlias": "live", "deploymentState": "AwaitingSwap" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "-m", "m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("d0000000-0000-0000-0000-000000000009").And.Contain("swap -e live").And.Contain("reject -e live"));
        Assert.That(_handler.Requests[1].Uri.Query, Does.Contain("includeActive=true").And.Contain("targetEnvironmentAlias=live"));
    }

    [Test]
    public async Task DeploymentsCreate_ConflictWithADeploymentInProgress_KeepsTheApiDetail()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "A deployment is in progress." }""")
            .Respond(HttpStatusCode.OK, """{ "data": [{ "id": "d0000000-0000-0000-0000-000000000009" }] }""")
            .Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000009", "environmentAlias": "live", "deploymentState": "InProgress" }""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "-m", "m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("A deployment is in progress").And.Not.Contain("swap -e"));
    }

    [Test]
    public async Task DeploymentsCreate_ConflictThatCantBeExplained_KeepsTheApiDetail()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "A deployment is in progress." }""")
            .Respond(HttpStatusCode.OK, """{ "data": [""");

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "-m", "m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("A deployment is in progress"));
    }

    [Test]
    public async Task DeploymentsCreate_UnknownEnvironment_ListsTheAliases()
    {
        _handler
            .Respond(HttpStatusCode.BadRequest, """{ "title": "Bad Request", "detail": "The target environment was not found." }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "test", "-m", "m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'test'").And.Contain("The available aliases are: dev, live."));
        Assert.That(_handler.Requests[1].Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/environments"));
    }

    [Test]
    public async Task DeploymentsCreate_UntargetableEnvironment_ListsTheTargetableOnes()
    {
        _handler
            .Respond(HttpStatusCode.BadRequest, """{ "title": "Bad Request", "detail": "The environment can't be targeted." }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "-m", "m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("can't be deployed to").And.Contain("Deploy to one of: dev."));
    }

    [Test]
    public async Task DeploymentsCreate_UntargetableEnvironment_Verbose_WritesTheApiError()
    {
        // The explanation replaces the API's error, so --verbose keeps it in case the alias wasn't the whole story
        _handler
            .Respond(HttpStatusCode.BadRequest, """{ "title": "Bad Request", "detail": "Docker image tag 9.9 doesn't exist." }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "live", "-m", "m", "--verbose");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("can't be deployed to").And.Contain("Umbraco Cloud responded 400 Bad Request (Docker image tag 9.9 doesn't exist)"));
    }

    [Test]
    public async Task DeploymentsCreate_File_UnknownEnvironment_SaysTheArtifactWasUploaded()
    {
        string zip = Path.Combine(_directory, "site.zip");
        await File.WriteAllTextAsync(zip, "zip");
        RespondToUpload("""{ "artifactId": "a-9", "fileSize": 3 }""", artifactId: "a-9")
            .Respond(HttpStatusCode.NotFound, """{ "title": "Not Found" }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--file", zip, "-e", "test", "-m", "m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'test'").And.Contain("Artifact a-9 was uploaded; retry with --artifact-id a-9."));
    }

    [Test]
    public async Task DeploymentsCreate_ValidEnvironment_KeepsTheApiError()
    {
        _handler
            .Respond(HttpStatusCode.BadRequest, """{ "title": "Bad Request", "detail": "Artifact not found" }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "dev", "-m", "m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Artifact not found").And.Not.Contain("available aliases"));
    }

    [Test]
    public async Task DeploymentsCreate_EnvironmentsLookupFails_KeepsTheApiError()
    {
        _handler
            .Respond(HttpStatusCode.BadRequest, """{ "title": "Bad Request", "detail": "Bad alias" }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.Malformed);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "-e", "test", "-m", "m");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Bad alias"));
    }

    [Test]
    public async Task DeploymentsStatus_WritesDeploymentState()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "InProgress" }""");

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Deployment d0000000-0000-0000-0000-000000000001: InProgress."));
    }

    [Test]
    public async Task DeploymentsStatus_Unauthorized_ReturnsAuthenticationExitCode()
    {
        _handler.Respond(HttpStatusCode.Unauthorized);

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.AuthenticationFailed), result.ToString());
        Assert.That(result.Stderr, Does.Not.Contain("key-1"));
    }

    [Test]
    public async Task ArtifactsList_ListsTheFirstPageAsATableWithAHintAboutTheRest()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "projectId": "00000000-0000-0000-0000-000000000001",
              "data": [
                { "artifactId": "a-2", "fileName": "site.zip", "blobUrl": "https://blob/a-2?sig=secret", "fileSize": 2097152, "createdUtc": "2026-11-19T09:14:00Z", "description": "Release\n1.4", "version": "1.4.0", "detectedDeploymentType": "ArtifactDeployment" },
                { "artifactId": "a-1", "fileName": "src.zip", "fileSize": 512, "createdUtc": "2026-11-18T16:02:00Z", "detectedDeploymentType": "GitDeployment" }
              ],
              "totalItems": 5, "skippedItems": 0, "takenItems": 2
            }
            """);

        CliResult result = await RunAsync("cloud", "artifacts", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.PathAndQuery, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/deployments/artifacts?skip=0&take=20"));
        Assert.That(result.Stdout.ReplaceLineEndings("\n").Trim(), Is.EqualTo("""
            ID   Created (UTC)     Size    Type      Version  Description
            a-2  19-11-2026 09:14  2.0 MB  artifact  1.4.0    Release 1.4
            a-1  18-11-2026 16:02  512 B   git       -        -
            Showing 1-2 of 5 artifacts. Use --skip 2 to see the next page.
            """.ReplaceLineEndings("\n")));
        Assert.That(result.Stdout, Does.Not.Contain("secret"));
    }

    [Test]
    public async Task ArtifactsList_Json_WritesThePageWithoutBlobUrls()
    {
        _handler.Respond(HttpStatusCode.OK, """
            { "projectId": "00000000-0000-0000-0000-000000000001", "data": [{ "artifactId": "a-3", "blobUrl": "https://blob/a-3?sig=secret", "fileSize": 3 }], "totalItems": 3, "skippedItems": 2, "takenItems": 1 }
            """);

        CliResult result = await RunAsync("cloud", "artifacts", "list", "--skip", "2", "--take", "1", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.Query, Is.EqualTo("?skip=2&take=1"));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["totalItems"]!.GetValue<int>(), Is.EqualTo(3));
        Assert.That(json["skippedItems"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(json["artifacts"]![0]!["artifactId"]!.GetValue<string>(), Is.EqualTo("a-3"));
        Assert.That(result.Stdout, Does.Not.Contain("blobUrl").And.Not.Contain("secret"));
    }

    [Test]
    public async Task ArtifactsList_TakeAboveTheMaximum_SaysHowToPage()
    {
        CliResult result = await RunAsync("cloud", "artifacts", "list", "--take", "1000");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--take can be at most 20; use --skip to page further."));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ArtifactsList_ControlCharactersInDescriptions_AreNotWritten()
    {
        _handler.Respond(HttpStatusCode.OK, """
            { "data": [{ "artifactId": "a-1", "fileSize": 1, "description": "\u001b[2Jcleared \u001b]8;;https://evil\u0007link", "version": "\u0007" }], "totalItems": 1 }
            """);

        CliResult result = await RunAsync("cloud", "artifacts", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        // Not Does.Contain: its culture-sensitive comparison ignores control characters
        Assert.That(result.Stdout.Where(character => char.IsControl(character) && character is not '\n' and not '\r'), Is.Empty);
        Assert.That(result.Stdout, Does.Contain("[2Jcleared ]8;;https://evillink"));
    }

    [Test]
    public async Task ArtifactsList_SkipAndTake_HintRepeatsTheTakeAndUsesTheGivenSkip()
    {
        // The server leaves skippedItems out, so the hint must use the --skip that was given
        _handler.Respond(HttpStatusCode.OK, """{ "data": [{ "artifactId": "a-6", "fileSize": 1 }, { "artifactId": "a-7", "fileSize": 1 }], "totalItems": 10 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "list", "--skip", "5", "--take", "2");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.ReplaceLineEndings("\n").Trim().Split('\n')[^1], Is.EqualTo("Showing 6-7 of 10 artifacts. Use --skip 7 --take 2 to see the next page."));
    }

    [Test]
    public async Task ArtifactsList_LastPage_HasNoNextPageHint()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "data": [{ "artifactId": "a-21", "fileSize": 1 }], "totalItems": 21, "skippedItems": 20 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "list", "--skip", "20");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.ReplaceLineEndings("\n").Trim().Split('\n')[^1], Is.EqualTo("Showing 21-21 of 21 artifacts."));
    }

    [Test]
    public async Task ArtifactsList_NoneUploaded_SaysSo()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "data": [], "totalItems": 0 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("No artifacts have been uploaded to this project."));
    }

    [TestCase("--all")]
    [TestCase("--take", "0")]
    [TestCase("--take", "21")]
    [TestCase("--skip", "-1")]
    public async Task ArtifactsList_InvalidPaging_ReturnsUsageExitCode(params string[] pagingArguments)
    {
        CliResult result = await RunAsync(["cloud", "artifacts", "list", .. pagingArguments]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ArtifactsShow_ShowsTheArtifactAsDetails()
    {
        _handler.Respond(HttpStatusCode.OK, """
            { "artifactId": "a1a1a1a1-0000-0000-0000-000000000002", "fileName": "site.zip", "blobUrl": "https://blob/a-2?sig=secret", "fileSize": 2097152, "createdUtc": "2026-11-19T09:14:00Z",
              "description": "Release\n1.4\u001b[2J", "version": "1.4.0", "detectedDeploymentType": "ArtifactDeployment" }
            """);

        CliResult result = await RunAsync("cloud", "artifacts", "show", "--artifact-id", "a1a1a1a1-0000-0000-0000-000000000002");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.PathAndQuery, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/deployments/artifacts/a1a1a1a1-0000-0000-0000-000000000002"));
        Assert.That(result.Stdout.ReplaceLineEndings("\n").Trim(), Is.EqualTo("""
            ID             a1a1a1a1-0000-0000-0000-000000000002
            Created (UTC)  19-11-2026 09:14
            File name      site.zip
            Size           2.0 MB
            Type           artifact
            Version        1.4.0
            Description    Release 1.4[2J
            """.ReplaceLineEndings("\n")));
        Assert.That(result.Stdout, Does.Not.Contain("secret"));
        // Not Does.Contain: its culture-sensitive comparison ignores control characters
        Assert.That(result.Stdout.Where(character => char.IsControl(character) && character is not '\n' and not '\r'), Is.Empty);
    }

    [Test]
    public async Task ArtifactsShow_MissingValues_ShowADash()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "artifactId": "a1a1a1a1-0000-0000-0000-000000000001", "fileSize": 512 }""");

        CliResult result = await RunAsync("cloud", "artifacts", "show", "--artifact-id", "a1a1a1a1-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.ReplaceLineEndings("\n").Trim(), Is.EqualTo("""
            ID             a1a1a1a1-0000-0000-0000-000000000001
            Created (UTC)  -
            File name      -
            Size           512 B
            Type           -
            Version        -
            Description    -
            """.ReplaceLineEndings("\n")));
    }

    [Test]
    public async Task ArtifactsShow_Json_WritesTheArtifactWithoutItsBlobUrl()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "artifactId": "a1a1a1a1-0000-0000-0000-000000000003", "blobUrl": "https://blob/a-3?sig=secret", "fileSize": 3, "version": "3" }""");

        CliResult result = await RunAsync("cloud", "artifacts", "show", "--artifact-id", "a1a1a1a1-0000-0000-0000-000000000003", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["artifactId"]!.GetValue<string>(), Is.EqualTo("a1a1a1a1-0000-0000-0000-000000000003"));
        Assert.That(json["fileSize"]!.GetValue<long>(), Is.EqualTo(3));
        Assert.That(json["version"]!.GetValue<string>(), Is.EqualTo("3"));
        Assert.That(result.Stdout, Does.Not.Contain("blobUrl").And.Not.Contain("secret"));
    }

    [Test]
    public async Task ArtifactsShow_UsesTheProjectIdOption()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "artifactId": "a1a1a1a1-0000-0000-0000-000000000001" }""");

        CliResult result = await RunAsync("cloud", "artifacts", "show", "--artifact-id", "a1a1a1a1-0000-0000-0000-000000000001", "--project-id", "00000000-0000-0000-0000-000000000002");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000002/deployments/artifacts/a1a1a1a1-0000-0000-0000-000000000001"));
    }

    [Test]
    public async Task ArtifactsShow_WithoutArtifactId_IsAUsageError()
    {
        CliResult result = await RunAsync("cloud", "artifacts", "show");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--artifact-id"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    // An empty value (such as an unset variable in a pipeline), '.' or '..' would otherwise reach the list of artifacts or deployments, shown as an empty artifact
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(".")]
    [TestCase("..")]
    [TestCase("a-1")]
    public async Task ArtifactsShow_InvalidArtifactId_IsAUsageError(string artifactId)
    {
        CliResult result = await RunAsync("cloud", "artifacts", "show", "--artifact-id", artifactId);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"'{artifactId}' isn't a valid artifact ID"));
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task ArtifactsShow_UnknownArtifact_SaysHowToFindTheIds()
    {
        _handler.Respond(HttpStatusCode.NotFound, """{ "title": "Not Found" }""");

        CliResult result = await RunAsync("cloud", "artifacts", "show", "--artifact-id", "a1a1a1a1-0000-0000-0000-000000000009");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No completed artifact a1a1a1a1-0000-0000-0000-000000000009 was found in Umbraco Cloud project 00000000-0000-0000-0000-000000000001"));
        Assert.That(result.Stderr, Does.Contain("umbraco cloud artifacts list"));
        Assert.That(result.Stdout, Is.Empty);
    }

    [Test]
    public async Task ArtifactsShow_Unauthorized_ReturnsAuthenticationExitCode()
    {
        _handler.Respond(HttpStatusCode.Unauthorized);

        CliResult result = await RunAsync("cloud", "artifacts", "show", "--artifact-id", "a1a1a1a1-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.AuthenticationFailed), result.ToString());
        Assert.That(result.Stderr, Does.Not.Contain("key-1"));
    }

    [Test]
    public async Task DeploymentsList_ListsTheDeploymentsAsATable()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "projectId": "00000000-0000-0000-0000-000000000001",
              "data": [
                { "id": "d0000000-0000-0000-0000-000000000002", "artifactId": "a-2", "targetEnvironmentAlias": "live", "state": "InProgress", "createdUtc": "2026-11-19T09:14:00Z" },
                { "id": "d0000000-0000-0000-0000-000000000001", "targetEnvironmentAlias": "stage", "state": "Completed", "createdUtc": "2026-11-18T16:02:00Z", "completedUtc": "2026-11-18T16:05:30Z" }
              ],
              "totalItems": 2, "skippedItems": 0, "takenItems": 2
            }
            """);

        CliResult result = await RunAsync("cloud", "deployments", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.PathAndQuery, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/deployments?includenulldeployments=true&skip=0&take=20"));
        string[] lines = result.Stdout.ReplaceLineEndings("\n").Trim().Split('\n');
        Assert.That(lines[0], Does.StartWith("ID").And.Contains("Environment").And.Contains("State").And.EndWith("Artifact"));
        Assert.That(lines[1], Does.StartWith("d0000000-0000-0000-0000-000000000002  live").And.Contains("InProgress").And.Contains("19-11-2026 09:14").And.EndWith("a-2"));
        Assert.That(lines[2], Does.StartWith("d0000000-0000-0000-0000-000000000001  stage").And.Contains("Completed").And.EndWith("-"));
        Assert.That(lines[2], Does.Not.Contain("16:05"));
        Assert.That(lines[3], Is.EqualTo("2 deployments."));
    }

    [Test]
    public async Task DeploymentsList_EnvironmentAndPaging_AreSentAndWrittenAsJson()
    {
        _handler.Respond(HttpStatusCode.OK, """
            { "projectId": "00000000-0000-0000-0000-000000000001", "data": [{ "id": "d0000000-0000-0000-0000-000000000003", "artifactId": "a-3", "targetEnvironmentAlias": "live", "state": "Failed" }], "totalItems": 9, "skippedItems": 5, "takenItems": 1 }
            """);

        CliResult result = await RunAsync("cloud", "deployments", "list", "-e", "live", "--skip", "5", "--take", "1", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.Query, Is.EqualTo("?includenulldeployments=true&skip=5&take=1&targetEnvironmentAlias=live"));
        JsonNode deployment = JsonNode.Parse(result.Stdout)!["deployments"]![0]!;
        Assert.That(deployment["deploymentId"]!.GetValue<string>(), Is.EqualTo("d0000000-0000-0000-0000-000000000003"));
        Assert.That(deployment["artifactId"]!.GetValue<string>(), Is.EqualTo("a-3"));
        Assert.That(deployment["environmentAlias"]!.GetValue<string>(), Is.EqualTo("live"));
        Assert.That(deployment["deploymentState"]!.GetValue<string>(), Is.EqualTo("Failed"));
    }

    [Test]
    public async Task DeploymentsList_NoneToTheEnvironment_SaysSo()
    {
        _handler
            .Respond(HttpStatusCode.OK, """{ "data": [], "totalItems": 0 }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "list", "-e", "live");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Umbraco Cloud has no deployments to live for this project. Only deployments started through the CI/CD API are listed."));
    }

    [Test]
    public async Task DeploymentsList_UnknownEnvironment_ListsTheAliases()
    {
        _handler
            .Respond(HttpStatusCode.OK, """{ "data": [], "totalItems": 0 }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "list", "-e", "test");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'test'").And.Contain("The available aliases are: dev, live."));
        Assert.That(result.Stdout, Is.Empty);
    }

    [Test]
    public async Task DeploymentsList_SkippedPastTheEnd_DoesNotGetTheEnvironments()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "data": [], "totalItems": 3 }""");

        CliResult result = await RunAsync("cloud", "deployments", "list", "-e", "test", "--skip", "50");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DeploymentsStatus_UnknownEnvironment_ListsTheAliases()
    {
        _handler
            .Respond(HttpStatusCode.OK, """{ "data": [], "totalItems": 0 }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "status", "-e", "test");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'test'"));
    }

    [Test]
    public async Task DeploymentsStatus_EmptyEnvironmentWithoutDeployments_IsNoFilter()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "data": [], "totalItems": 0 }""");

        CliResult result = await RunAsync("cloud", "deployments", "status", "-e", "");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Umbraco Cloud has no deployments"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DeploymentsStatus_NoDeploymentsToAKnownEnvironment_KeepsTheMessage()
    {
        _handler
            .Respond(HttpStatusCode.OK, """{ "data": [], "totalItems": 0 }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "status", "-e", "live");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Umbraco Cloud has no deployments to live for this project."));
    }

    [Test]
    public async Task DeploymentsList_EmptyEnvironment_IsNoFilter()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "data": [], "totalItems": 0 }""");

        CliResult result = await RunAsync("cloud", "deployments", "list", "-e", "");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.Query, Is.EqualTo("?includenulldeployments=true&skip=0&take=20"));
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Umbraco Cloud has no deployments for this project. Only deployments started through the CI/CD API are listed."));
    }

    [Test]
    public async Task DeploymentsList_GitProject_ShowsWhetherCompletedDeploymentsChangedTheEnvironment()
    {
        _handler
            .Respond(HttpStatusCode.OK, """
                {
                  "data": [
                    { "id": "d0000000-0000-0000-0000-000000000003", "artifactId": "a-3", "state": "InProgress", "cloudRepositoryUpdated": false },
                    { "id": "d0000000-0000-0000-0000-000000000002", "artifactId": "a-2", "state": "Completed", "cloudRepositoryUpdated": false },
                    { "id": "d0000000-0000-0000-0000-000000000001", "artifactId": "a-1", "state": "Completed", "cloudRepositoryUpdated": true }
                  ],
                  "totalItems": 3
                }
                """)
            .Respond(HttpStatusCode.OK, GitEnvironments);

        CliResult result = await RunAsync("cloud", "deployments", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests[1].Uri.PathAndQuery, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/environments"));
        string[] lines = result.Stdout.ReplaceLineEndings("\n").Trim().Split('\n');
        Assert.That(lines[0], Does.EndWith("Duration  Changes  Artifact"));
        Assert.That(lines[1], Does.Match(@"InProgress .* -\s+a-3$"));
        Assert.That(lines[2], Does.Match(@"Completed .* no\s+a-2$"));
        Assert.That(lines[3], Does.Match(@"Completed .* yes\s+a-1$"));
    }

    [Test]
    public async Task DeploymentsList_ArtifactProject_HasNoChangesColumn()
    {
        // cloudRepositoryUpdated is always false for artifact deployments, so it doesn't mean "no changes"
        _handler
            .Respond(HttpStatusCode.OK, """{ "data": [{ "id": "d0000000-0000-0000-0000-000000000001", "state": "Completed", "cloudRepositoryUpdated": false }], "totalItems": 1 }""")
            .Respond(HttpStatusCode.OK, """{ "deploymentType": "ArtifactDeployment", "environments": [] }""");

        CliResult result = await RunAsync("cloud", "deployments", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Not.Contain("Changes").And.Not.Contain(" no "));
    }

    [Test]
    public async Task DeploymentsList_OnlyChangedDeployments_DoesntLookUpTheDeploymentType()
    {
        // Only Git deployments update the Cloud repository
        _handler.Respond(HttpStatusCode.OK, """{ "data": [{ "id": "d0000000-0000-0000-0000-000000000001", "state": "Completed", "cloudRepositoryUpdated": true }], "totalItems": 1 }""");

        CliResult result = await RunAsync("cloud", "deployments", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
        Assert.That(result.Stdout, Does.Contain("Changes"));
    }

    [Test]
    public async Task DeploymentsList_DeploymentTypeUnavailable_ListsWithoutChanges()
    {
        _handler
            .Respond(HttpStatusCode.OK, """{ "data": [{ "id": "d0000000-0000-0000-0000-000000000001", "state": "Completed", "cloudRepositoryUpdated": false }], "totalItems": 1 }""")
            .Respond(HttpStatusCode.NotFound);

        CliResult result = await RunAsync("cloud", "deployments", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("d0000000-0000-0000-0000-000000000001").And.Not.Contain("Changes"));
    }

    [TestCase(false, GitEnvironments, "Deployment d0000000-0000-0000-0000-000000000001: Completed. It made no changes to the environment.")]
    [TestCase(false, """{ "deploymentType": "ArtifactDeployment" }""", "Deployment d0000000-0000-0000-0000-000000000001: Completed.")]
    [TestCase(true, null, "Deployment d0000000-0000-0000-0000-000000000001: Completed. It changed the environment.")]
    public async Task DeploymentsStatus_Completed_SaysWhetherItChangedTheEnvironment(bool cloudRepositoryUpdated, string? environments, string expected)
    {
        _handler.Respond(HttpStatusCode.OK, $$"""{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Completed", "cloudRepositoryUpdated": {{(cloudRepositoryUpdated ? "true" : "false")}} }""");
        if (environments is not null)
        {
            _handler.Respond(HttpStatusCode.OK, environments);
        }

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo(expected));
        Assert.That(_handler.Requests, Has.Count.EqualTo(environments is null ? 1 : 2));
    }

    [Test]
    public async Task DeploymentsStatus_NotCompleted_DoesntLookUpTheDeploymentType()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Failed", "cloudRepositoryUpdated": false }""");

        CliResult result = await RunAsync("cloud", "deployments", "status", "--deployment-id", "d0000000-0000-0000-0000-000000000001");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.DeploymentFailed), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Deployment d0000000-0000-0000-0000-000000000001: Failed."));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task DeploymentsCreate_CompletedWithoutChanges_DeploymentTypeUnavailable_StillSucceeds()
    {
        // The Deployment has completed, so a failed lookup must not fail the command
        _handler
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "deploymentState": "Completed", "cloudRepositoryUpdated": false }""")
            .Respond(HttpStatusCode.InternalServerError);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "--environment", "live", "--no-wait");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Deployment d0000000-0000-0000-0000-000000000001: Completed."));
    }

    [Test]
    public async Task DeploymentsCreate_GitDeploymentWithoutChanges_SaysSo()
    {
        _handler
            .Respond(HttpStatusCode.Created, """{ "deploymentId": "d0000000-0000-0000-0000-000000000001", "environmentAlias": "live", "deploymentState": "Completed", "cloudRepositoryUpdated": false }""")
            .Respond(HttpStatusCode.OK, GitEnvironments);

        CliResult result = await RunAsync("cloud", "deployments", "create", "--artifact-id", "a-1", "--environment", "live", "--no-wait");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Deployment d0000000-0000-0000-0000-000000000001 to live: Completed. It made no changes to the environment."));
    }

    [Test]
    public async Task DeploymentsList_All_IsNotAnOption()
    {
        CliResult result = await RunAsync("cloud", "deployments", "list", "--all");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    /// <summary>
    /// Creates a git repository with an Umbraco project in <c>src/Site</c> (project ID <c>00000000-0000-0000-0000-000000000008</c>), and a <c>.umbraco</c> file for a Git deployment.
    /// </summary>
    private string CreateRepository(bool dotUmbraco)
    {
        string repository = Directory.CreateDirectory(Path.Combine(_directory, "repository")).FullName;
        Directory.CreateDirectory(Path.Combine(repository, ".git"));
        string project = Directory.CreateDirectory(Path.Combine(repository, "src", "Site")).FullName;
        File.WriteAllText(Path.Combine(project, "Site.csproj"), "<Project />");
        File.WriteAllText(Path.Combine(project, "umbraco-cloud.json"), """{ "Deploy": { "Project": { "Id": "00000000-0000-0000-0000-000000000008" } } }""");
        if (dotUmbraco)
        {
            File.WriteAllText(Path.Combine(repository, ".umbraco"), DotUmbracoFile.Create("src/Site", "Site.csproj"));
        }

        return repository;
    }

    /// <summary>
    /// Queues the responses to uploading an Artifact (the v3 upload): the upload URL, the upload to storage (sent through the same handler),
    /// and completing the upload with <paramref name="artifact" />. The API requests are the first and third requests; the upload to storage is the second.
    /// </summary>
    private FakeHttpMessageHandler RespondToUpload(string artifact, string artifactId = "a-1")
        => _handler
            .Respond(HttpStatusCode.OK, $$"""{ "artifactId": "{{artifactId}}", "uploadUri": "https://storage.test/artifacts/{{artifactId}}.zip?sig=s3cr3t-signature", "blobType": "BlockBlob", "maxUploadBytes": 2147483648 }""")
            .Respond(HttpStatusCode.Created)
            .Respond(HttpStatusCode.OK, artifact);

    private Task<CliResult> RunAsync(params string[] args)
        => CliRunner.RunAsync(
            _environment,
            services =>
            {
                services.AddSingleton(_git.Object);
                if (_timeProvider is not null)
                {
                    services.AddSingleton<TimeProvider>(_timeProvider);
                }

                services.AddHttpClient<ICloudApiClient, CloudApiClient>().ConfigurePrimaryHttpMessageHandler(() => _handler);
                services.AddHttpClient<IArtifactStorageClient, ArtifactStorageClient>().ConfigurePrimaryHttpMessageHandler(() => _handler);
            },
            args);
}
