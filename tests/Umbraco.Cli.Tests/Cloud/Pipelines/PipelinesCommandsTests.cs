using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Tests.TestHelpers;
using static Umbraco.Cli.Tests.Cloud.Pipelines.PipelineFixtures;

namespace Umbraco.Cli.Tests.Cloud.Pipelines;

[TestFixture]
public class PipelinesCommandsTests
{
    private const string ApiKey = "test-api-key-4f1e";
    private const string WorkflowPath = ".github/workflows/umbraco-cloud.yml";

    private string _root = null!;
    private string _repository = null!;
    private FakeEnvironment _environment = null!;
    private Mock<ICloudApiClient> _cloudApi = null!;
    private Mock<IPrompter> _prompter = null!;
    private CliVersion _cliVersion = null!;
    private Mock<IGit> _git = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        _repository = Path.Combine(_root, "repo");
        Directory.CreateDirectory(Path.Combine(_repository, ".git"));
        WriteProject(Path.Combine(_repository, "src", "MySite"), "net10.0");

        _environment = new FakeEnvironment(_repository) { DataDirectory = Path.Combine(_root, ".data") };
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = ApiKey;
        _cloudApi = new Mock<ICloudApiClient>(MockBehavior.Strict);
        _prompter = new Mock<IPrompter>(MockBehavior.Strict);
        _cliVersion = new CliVersion("1.2.3", IsPublicRelease: true);
        _git = new Mock<IGit>();
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, recursive: true);

    [Test]
    public async Task Create_GitHub_WritesWorkflowAndListsSetup()
    {
        RespondWith(ThreeEnvironments(slotOnLive: true));

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string workflow = File.ReadAllText(Path.Combine(_repository, WorkflowPath));
        Assert.That(workflow, Does.Contain("PROJECT_PATH: \"src/MySite/MySite.csproj\""));
        Assert.That(workflow, Does.Contain("environment: \"live\""));
        Assert.That(workflow, Does.Contain("UMBRACO_CLI_VERSION: \"1.2.3\""));
        Assert.That(result.Stdout, Does.StartWith($"Wrote {WorkflowPath}: deploys to dev → stage → live (rolling update on live)."));
        Assert.That(result.Stdout, Does.Contain("  - Add the repository secret UMBRACO_CLOUD_API_KEY"));
    }

    [Test]
    public async Task Create_AzureDevOps_WritesAzurePipelinesFile()
    {
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "azure-devops", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_repository, "azure-pipelines.yml")), Does.Contain("- stage: Deploy_live"));
        Assert.That(result.Stdout, Does.Contain("Create a pipeline in Azure DevOps from azure-pipelines.yml."));
    }

    [Test]
    public async Task Create_ExistingFile_IsUsageErrorWithoutForce()
    {
        string path = WriteFile(WorkflowPath, "mine");

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"{WorkflowPath} already exists."));
        Assert.That(result.Stderr, Does.Contain("--force"));
        Assert.That(File.ReadAllText(path), Is.EqualTo("mine"));
    }

    [Test]
    public async Task Create_ExistingFile_Force_Overwrites()
    {
        string path = WriteFile(WorkflowPath, "mine");
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite", "--force");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(path), Does.StartWith("# Deploys this site"));
    }

    [Test]
    public async Task Create_DryRun_WritesNothingAndPrintsTheFile()
    {
        WriteFile(WorkflowPath, "mine");
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite", "--dry-run");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.StartWith("# Deploys this site"));
        Assert.That(result.Stderr, Does.Contain("Add the repository secret UMBRACO_CLOUD_API_KEY"));
        Assert.That(File.ReadAllText(Path.Combine(_repository, WorkflowPath)), Is.EqualTo("mine"));
    }

    [Test]
    public async Task Create_NoProvider_NonInteractive_IsUsageError()
    {
        CliResult result = await RunAsync("cloud", "pipelines", "create", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--provider github"));
    }

    [Test]
    public async Task Create_NoProvider_Interactive_Prompts()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter
            .Setup(x => x.SelectAsync(It.IsAny<string>(), new[] { "GitHub Actions", "Azure Pipelines" }, It.IsAny<CancellationToken>()))
            .ReturnsAsync("Azure Pipelines");
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_repository, "azure-pipelines.yml")), Is.True);
    }

    [Test]
    public async Task Create_NonInteractiveOption_DoesNotPrompt()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--project", "src/MySite", "--non-interactive");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
    }

    [Test]
    public async Task Create_OutsideGitRepository_IsUsageError()
    {
        Directory.Delete(Path.Combine(_repository, ".git"));

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("isn't in a git repository"));
    }

    [Test]
    public async Task Create_NoWebProject_IsUsageError()
    {
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No web project was found"));
        Assert.That(result.Stderr, Does.Contain("--project"));
        Assert.That(File.Exists(Path.Combine(_repository, WorkflowPath)), Is.False);
    }

    [Test]
    public async Task Create_ProjectOutsideRepository_IsUsageError()
    {
        WriteProject(Path.Combine(_root, "outside"), "net10.0");

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "../outside");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("outside the git repository"));
    }

    [Test]
    public async Task Create_GitDeploymentProject_FailsWithExample()
    {
        RespondWith(ThreeEnvironments() with { DeploymentType = DeploymentTypes.Git });

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("uses Git deployments"));
        Assert.That(result.Stderr, Does.Contain("docs/examples/github-actions/git-deployment.yml"));
        Assert.That(File.Exists(Path.Combine(_repository, WorkflowPath)), Is.False);
    }

    [Test]
    public async Task Create_NoDeploymentType_Fails()
    {
        RespondWith(ThreeEnvironments() with { DeploymentType = null });

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("didn't say which deployment type"));
    }

    [Test]
    public async Task Create_FromSubdirectory_WritesAtRepositoryRoot()
    {
        _environment.CurrentDirectory = Path.Combine(_repository, "src", "MySite");
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_repository, WorkflowPath)), Does.Contain("PROJECT_PATH: \"src/MySite/MySite.csproj\""));
        Assert.That(Directory.Exists(Path.Combine(_repository, "src", "MySite", ".github")), Is.False);
    }

    [Test]
    public async Task Create_FromRepositoryRoot_FindsTheConnectedProject()
    {
        // An Artifact project has no .umbraco file, so the project is found as the other Cloud commands find it: by its fixed UserSecretsId below the repository root
        File.WriteAllText(
            Path.Combine(_repository, "src", "MySite", "MySite.csproj"),
            $"<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n    <UserSecretsId>umbraco-cloud-{ProjectId}</UserSecretsId>\n  </PropertyGroup>\n</Project>\n");
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_repository, WorkflowPath)), Does.Contain("PROJECT_PATH: \"src/MySite/MySite.csproj\""));
    }

    [Test]
    public async Task Create_TriggersOnTheRepositoryBranch()
    {
        _git.Setup(x => x.GetDefaultBranchAsync(_repository, It.IsAny<CancellationToken>())).ReturnsAsync("master");
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_repository, WorkflowPath)), Does.Contain("branches: [\"master\"]"));
        Assert.That(result.Stdout, Does.Contain("Runs on pushes to master."));
    }

    [Test]
    public async Task Create_NoBranch_TriggersOnMain()
    {
        // A detached HEAD, or no git: the GitHub and Azure DevOps default
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_repository, WorkflowPath)), Does.Contain("branches: [\"main\"]"));
    }

    [Test]
    public async Task Create_GlobalJson_UsesIt()
    {
        WriteFile("global.json", "{ \"sdk\": { \"version\": \"10.0.100\" } }");
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_repository, WorkflowPath)), Does.Contain("global-json-file: global.json"));
    }

    [Test]
    public async Task Create_Net11Project_InstallsDotnet11()
    {
        WriteProject(Path.Combine(_repository, "src", "MySite"), "net11.0");
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_repository, WorkflowPath)), Does.Contain("dotnet-version: \"11.0.x\""));
    }

    [TestCase("text")]
    [TestCase("json")]
    public async Task Create_NeverPrintsOrWritesTheApiKey(string output)
    {
        RespondWith(ThreeEnvironments(slotOnLive: true));

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite", "-o", output);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout + result.Stderr, Does.Not.Contain(ApiKey));
        Assert.That(File.ReadAllText(Path.Combine(_repository, WorkflowPath)), Does.Not.Contain(ApiKey));
    }

    [Test]
    public async Task Create_DevBuild_Warns()
    {
        _cliVersion = new CliVersion("0.2.1-alpha.18", IsPublicRelease: false);
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Umbraco CLI 0.2.1-alpha.18, which isn't published on nuget.org"));
    }

    [Test]
    public async Task Create_PublicRelease_DoesNotWarn()
    {
        RespondWith(ThreeEnvironments());

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Not.Contain("nuget.org"));
    }

    [Test]
    public async Task Create_JsonOutput_DescribesThePipeline()
    {
        RespondWith(Artifact([.. ThreeEnvironments(slotOnLive: true).Environments, Flexible("f1", "feature")]));

        CliResult result = await RunAsync("cloud", "pipelines", "create", "--provider", "github", "--project", "src/MySite", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["path"]!.GetValue<string>(), Is.EqualTo(WorkflowPath));
        Assert.That(json["provider"]!.GetValue<string>(), Is.EqualTo("github"));
        Assert.That(json["projectId"]!.GetValue<string>(), Is.EqualTo(ProjectId));
        Assert.That(json["projectPath"]!.GetValue<string>(), Is.EqualTo("src/MySite/MySite.csproj"));
        Assert.That(json["branch"]!.GetValue<string>(), Is.EqualTo("main"));
        JsonArray environments = json["environments"]!.AsArray();
        Assert.That(environments.Select(environment => environment!["alias"]!.GetValue<string>()), Is.EqualTo(new[] { "dev", "stage", "live" }));
        Assert.That(environments[2]!["rollingUpdate"]!.GetValue<bool>(), Is.True);
        Assert.That(json["flexibleEnvironments"]!.AsArray().Select(alias => alias!.GetValue<string>()), Is.EqualTo(new[] { "feature" }));
        Assert.That(json["setupSteps"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(json.AsObject().ContainsKey("content"), Is.False);
    }

    private void RespondWith(ProjectEnvironmentList environments)
        => _cloudApi
            .Setup(x => x.ListEnvironmentsAsync(It.Is<CloudCredentials>(credentials => credentials.ProjectId == ProjectId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(environments);

    private static void WriteProject(string directory, string targetFramework)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            Path.Combine(directory, "MySite.csproj"),
            $"<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <TargetFramework>{targetFramework}</TargetFramework>\n  </PropertyGroup>\n</Project>\n");
    }

    private string WriteFile(string relativePath, string content)
    {
        string path = Path.Combine(_repository, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private Task<CliResult> RunAsync(params string[] args)
        => CliRunner.RunAsync(
            _environment,
            services =>
            {
                services.AddSingleton(_cloudApi.Object);
                services.AddSingleton(_prompter.Object);
                services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero)));
                services.AddSingleton(_cliVersion);
                services.AddSingleton(_git.Object);
            },
            args);
}
