using System.Text.Json.Nodes;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud.Prepare;

[TestFixture]
internal class CloudPrepareCommandTests : CloudProjectCommandTestBase
{
    private static readonly (string Id, string Version)[] CloudPackages =
    [
        ("Umbraco.Cms", "17.7.0"),
        ("Umbraco.Cloud.Cms", "17.2.3"),
        ("Umbraco.Cloud.StorageProviders.AzureBlob", "17.1.0"),
        ("Umbraco.Deploy.Cloud", "17.3.1"),
    ];

    [Test]
    public async Task AddsMissingPackagesAndKeepsReferencedOnes()
    {
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"), ("Umbraco.Deploy.Cloud", "16.0.6"));

        CliResult result = await RunAsync("cloud", "prepare", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["created"]!.GetValue<bool>(), Is.False);
        Assert.That(json["cmsVersion"]!.GetValue<string>(), Is.EqualTo("17.7.0"));
        Assert.That(json["releaseType"]!.GetValue<string>(), Is.EqualTo("LTS"));
        Assert.That(json["packages"]!.AsArray().Select(package => $"{package!["id"]} {package["version"]} {package["action"]}"), Is.EqualTo(new[]
        {
            "Umbraco.Cloud.Cms 17.2.3 added",
            "Umbraco.Cloud.StorageProviders.AzureBlob 17.1.0 added",
            "Umbraco.Deploy.Cloud 16.0.6 referenced",
        }));
        Assert.That(result.Stderr, Does.Contain("warning: Umbraco.Deploy.Cloud 16.0.6 doesn't match Umbraco 17"));
        Assert.That(result.Stderr, Does.Contain("hint: The Cloud scaffold's .gitignore also ignores"));

        string[] add = _commands.First(command => command[0] == "package");
        Assert.That(add, Is.EqualTo(new[] { "package", "add", "Umbraco.Cloud.Cms", "--version", "17.2.3", "--project", project, "--no-restore" }));
        Assert.That(File.Exists(Path.Combine(_directory, ".umbraco")), Is.False);
        Assert.That(File.Exists(Path.Combine(_directory, "umbraco-cloud.json")), Is.True);
    }

    [Test]
    public async Task WithCentralPackageManagement_AddsPackagesWithARestore()
    {
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        File.WriteAllText(Path.Combine(_directory, "Directory.Packages.props"), "<Project />");

        CliResult result = await RunAsync("cloud", "prepare", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] add = _commands.First(command => command[0] == "package");
        Assert.That(add, Is.EqualTo(new[] { "package", "add", "Umbraco.Cloud.Cms", "--version", "17.2.3", "--project", project }));
    }

    [Test]
    public async Task GitDeployment_WritesDotUmbraco()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("cloud", "prepare", "--deployment-type", "git", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_directory, ".umbraco")), Does.Contain("csproj = \"Site.csproj\""));
    }

    [Test]
    public async Task OlderThan17_ReturnsUsageExitCode()
    {
        CreateExistingProject(("Umbraco.Cms", "13.16.2"));

        CliResult result = await RunAsync("cloud", "prepare");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("supports Umbraco 17 and later"));
    }

    [Test]
    public async Task NotAnUmbracoProject_ReturnsUsageExitCode()
    {
        CreateExistingProject(("Newtonsoft.Json", "13.0.3"));

        CliResult result = await RunAsync("cloud", "prepare");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("is not an Umbraco project"));
    }

    [Test]
    public async Task NoProjectFile_ReturnsUsageExitCodePointingToTheProject()
    {
        CliResult result = await RunAsync("cloud", "prepare");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--project").And.Contain("umbraco cloud init --name"));
        Assert.That(result.Stderr.IndexOf("--project", StringComparison.Ordinal), Is.LessThan(result.Stderr.IndexOf("umbraco cloud init --name", StringComparison.Ordinal)));
    }

    [Test]
    public async Task NoProjectFile_Interactive_FailsWithoutAPrompt()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;

        CliResult result = await RunAsync("cloud", "prepare");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No project file was found").And.Contain("--project"));
        _prompter.VerifyNoOtherCalls();
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task ProjectOption_AcceptsADirectoryOrAProjectFile()
    {
        CreateExistingProject(Path.Combine("src", "Site"), ("Umbraco.Cms", "17.7.0"));

        CliResult directory = await RunAsync("cloud", "prepare", "--project", "src/Site", "--no-build");
        CliResult file = await RunAsync("cloud", "prepare", "--project", "src/Site/Site.csproj", "--no-build");

        Assert.That(directory.ExitCode, Is.EqualTo(ExitCodes.Success), directory.ToString());
        Assert.That(file.ExitCode, Is.EqualTo(ExitCodes.Success), file.ToString());
    }

    [Test]
    public async Task AlreadyPrepared_SaysSoAndWritesNothing()
    {
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        CliResult first = await RunAsync("cloud", "prepare", "--no-build", "-o", "json");
        Assert.That(first.ExitCode, Is.EqualTo(ExitCodes.Success), first.ToString());
        CreateExistingProject(CloudPackages);

        CliResult second = await RunAsync("cloud", "prepare", "--no-build", "-o", "json");

        Assert.That(second.ExitCode, Is.EqualTo(ExitCodes.Success), second.ToString());
        JsonNode json = JsonNode.Parse(second.Stdout)!;
        Assert.That(json["filesWritten"]!.AsArray(), Is.Empty);
        Assert.That(json["packages"]!.AsArray().Select(package => package!["action"]!.GetValue<string>()), Does.Not.Contain("added"));

        CliResult third = await RunAsync("cloud", "prepare", "--no-build");

        Assert.That(third.ExitCode, Is.EqualTo(ExitCodes.Success), third.ToString());
        Assert.That(third.Stdout, Does.StartWith($"{project} (Umbraco 17.7.0) is already prepared for Umbraco Cloud."));
    }

    [Test]
    public async Task SomethingMissing_SaysPrepared()
    {
        CreateExistingProject(CloudPackages);

        CliResult result = await RunAsync("cloud", "prepare", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_directory, "umbraco-cloud.json")), Is.True);
        Assert.That(result.Stdout, Does.StartWith("Prepared "));
    }

    [Test]
    public async Task AddFormsAlreadyReferenced_IsAlreadyPrepared()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        CliResult first = await RunAsync("cloud", "prepare", "--add", "forms", "--no-build");
        Assert.That(first.ExitCode, Is.EqualTo(ExitCodes.Success), first.ToString());
        CreateExistingProject([.. CloudPackages, ("Umbraco.Forms", "17.5.2"), ("Umbraco.Forms.Deploy", "17.0.1")]);

        CliResult second = await RunAsync("cloud", "prepare", "--add", "forms", "--no-build");

        Assert.That(second.ExitCode, Is.EqualTo(ExitCodes.Success), second.ToString());
        Assert.That(second.Stdout, Does.Contain("is already prepared for Umbraco Cloud."));
    }

    [Test]
    public async Task IntegrationPackageUnavailable_IsPartlyPrepared()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        CliResult first = await RunAsync("cloud", "prepare", "--add", "forms", "--no-build");
        Assert.That(first.ExitCode, Is.EqualTo(ExitCodes.Success), first.ToString());
        CreateExistingProject([.. CloudPackages, ("Umbraco.Forms", "17.5.2")]);
        _nuGet = new FakeNuGetClient()
            .Add("Umbraco.Cms", "17.0.0", new DateTimeOffset(2025, 11, 27, 0, 0, 0, TimeSpan.Zero))
            .Add("Umbraco.Forms.Deploy", "18.0.1");

        CliResult second = await RunAsync("cloud", "prepare", "--add", "forms", "--no-build");

        Assert.That(second.ExitCode, Is.EqualTo(ExitCodes.Success), second.ToString());
        Assert.That(second.Stdout, Does.StartWith("Partly prepared ").And.Contain("Skipped Umbraco.Forms.Deploy"));
        Assert.That(second.Stdout, Does.Not.Contain("already prepared"));
    }

    [Test]
    public async Task DotUmbracoPointingElsewhere_IsPartlyPrepared()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        CliResult first = await RunAsync("cloud", "prepare", "--deployment-type", "git", "--no-build");
        Assert.That(first.ExitCode, Is.EqualTo(ExitCodes.Success), first.ToString());
        CreateExistingProject(CloudPackages);
        string dotUmbraco = Path.Combine(_directory, ".umbraco");
        File.WriteAllText(dotUmbraco, File.ReadAllText(dotUmbraco).Replace("Site.csproj", "Other.csproj", StringComparison.Ordinal));

        CliResult second = await RunAsync("cloud", "prepare", "--deployment-type", "git", "--no-build");

        Assert.That(second.ExitCode, Is.EqualTo(ExitCodes.Success), second.ToString());
        Assert.That(second.Stderr, Does.Contain("it was left unchanged"));
        Assert.That(second.Stdout, Does.StartWith("Partly prepared "));
    }

    [Test]
    public async Task Json_CreatedIsFalse()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("cloud", "prepare", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["created"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public async Task Help_ShowsOnlyPrepareOptions()
    {
        CliResult result = await RunAsync("cloud", "prepare", "--help");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("--project").And.Contain("--add").And.Contain("--deployment-type"));
        Assert.That(result.Stdout, Does.Not.Contain("--name").And.Not.Contain("--version").And.Not.Contain("--development-mode").And.Not.Contain("--exclude-gitignore").And.Not.Contain("--allow-end-of-life").And.Not.Contain("template-options"));
    }

    [Test]
    public async Task UnknownToken_ReturnsUsageExitCode()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("cloud", "prepare", "--version", "18");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
    }

    [Test]
    public async Task Configuration_Configured_PullsThemIntoTheRepository()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "project-1";
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _git.Setup(x => x.GetRepositoryRootAsync(_directory, It.IsAny<CancellationToken>())).ReturnsAsync(_directory);
        _git.Setup(x => x.IsIgnoredAsync(_directory, LocalEnvironmentFile.FileName, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.Is<CloudCredentials>(credentials => credentials.ProjectId == "project-1"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectConfiguration("development", new Dictionary<string, string> { ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t" }));

        CliResult result = await RunAsync("cloud", "prepare", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["configuration"]!.GetValue<string>(), Is.EqualTo("pulled"));
        Assert.That(JsonNode.Parse(result.Stdout)!["configurationEnvironment"]!.GetValue<string>(), Is.EqualTo("development"));
        Assert.That(LocalEnvironmentFile.Read(Path.Combine(_directory, LocalEnvironmentFile.FileName))["UMBRACO_DEPLOY_API_SECRET"], Is.EqualTo("s3cr3t"));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task Configuration_PullFails_OnlyWarns()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "project-1";
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.IsAny<CloudCredentials>(), null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CloudApiException(System.Net.HttpStatusCode.NotFound, "Not available."));

        CliResult result = await RunAsync("cloud", "prepare", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Couldn't pull the configuration").And.Contain("umbraco cloud configuration pull"));
        Assert.That(result.Stdout, Does.Contain("1. Pull the configuration from Umbraco Cloud"));
    }
}
