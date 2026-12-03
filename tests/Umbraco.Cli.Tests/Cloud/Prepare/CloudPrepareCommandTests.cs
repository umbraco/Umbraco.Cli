using System.CommandLine;
using System.Text.Json.Nodes;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Prepare;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.UserSecrets;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud.Prepare;

[TestFixture]
internal class CloudPrepareCommandTests : CloudProjectCommandTestBase
{
    protected override Action<Command, Func<IServiceProvider>>? ExtendRootCommand => (root, services) => root.Subcommands.Single(command => command.Name == "cloud").Subcommands.Add(CloudPrepareCommand.Create(services));

    private const string ProjectId = "00000000-0000-0000-0000-000000000001";

    private const string FixedId = "umbraco-cloud-" + ProjectId;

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
        Assert.That(File.Exists(Path.Combine(_directory, "umbraco-cloud.json")), Is.False);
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
    public async Task TextOutput_SaysWhichPackagesWereAddedAndKept()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"), ("Umbraco.Deploy.Cloud", "17.3.1"));

        CliResult result = await RunAsync("cloud", "prepare", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("  Added Umbraco.Cloud.Cms 17.2.3 (").And.Contain("  Kept Umbraco.Deploy.Cloud 17.3.1 (already referenced)."));
    }

    [TestCase(null)]
    [TestCase("artifact")]
    public async Task ArtifactDeployment_IsTheDefaultAndCanBeGiven(string? deploymentType)
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        string[] option = deploymentType is null ? [] : ["--deployment-type", deploymentType];

        CliResult result = await RunAsync(["cloud", "prepare", .. option, "--no-build", "-o", "json"]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["deploymentType"]!.GetValue<string>(), Is.EqualTo("artifact"));
        Assert.That(File.Exists(Path.Combine(_directory, ".umbraco")), Is.False);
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
        Assert.That(result.Stderr, Does.Contain("--project").And.Contain("umbraco new --name"));
        Assert.That(result.Stderr.IndexOf("--project", StringComparison.Ordinal), Is.LessThan(result.Stderr.IndexOf("umbraco new --name", StringComparison.Ordinal)));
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
        Assert.That(third.Stdout, Does.StartWith($"{Path.GetFileName(project)} (Umbraco 17.7.0) is already prepared for Umbraco Cloud."));
    }

    [Test]
    public async Task SomethingMissing_SaysPrepared()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("cloud", "prepare", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_directory, "umbraco-cloud.json")), Is.False);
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
    public async Task Configuration_Configured_PullsThemIntoTheUserSecrets()
    {
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.Is<CloudCredentials>(credentials => credentials.ProjectId == ProjectId), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectConfiguration("development", new Dictionary<string, string> { ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t" }));

        CliResult result = await RunAsync("cloud", "prepare", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("pulled"));
        Assert.That(json["configurationEnvironment"]!.GetValue<string>(), Is.EqualTo("development"));
        Assert.That(json["userSecretsId"]!.GetValue<string>(), Is.EqualTo(FixedId));
        Assert.That(CsprojUserSecretsId.Read(project), Is.EqualTo(FixedId));
        Assert.That(UserSecretsFile.Load(SecretsPath(FixedId)).Flatten()["UMBRACO_DEPLOY_API_SECRET"], Is.EqualTo("s3cr3t"));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task CloudPrepare_ExistingRandomId_ReplacesIt()
    {
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        File.WriteAllText(project, ProjectFile.Replace("<PropertyGroup>\n", "<PropertyGroup>\n    <UserSecretsId>5d2c1b0a-random</UserSecretsId>\n", StringComparison.Ordinal));
        Directory.CreateDirectory(Path.GetDirectoryName(SecretsPath("5d2c1b0a-random"))!);
        File.WriteAllText(SecretsPath("5d2c1b0a-random"), """{ "ConnectionStrings": { "umbracoDbDSN": "my-own" } }""");
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;

        CliResult result = await RunAsync("cloud", "prepare", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(CsprojUserSecretsId.Read(project), Is.EqualTo(FixedId));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["csprojUpdated"]!.GetValue<bool>(), Is.True);
        Assert.That(json["copiedValues"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(UserSecretsFile.Load(SecretsPath(FixedId)).Flatten(), Is.EquivalentTo(new Dictionary<string, string> { ["ConnectionStrings:umbracoDbDSN"] = "my-own" }));
        Assert.That(File.Exists(SecretsPath("5d2c1b0a-random")), Is.True, "the old store is kept");
        Assert.That(Directory.Exists(_environment.DataDirectory), Is.False, "credentials are never saved");

        // Run again, the ID is the project's: nothing changes
        CliResult again = await RunAsync("cloud", "prepare", "--no-build", "-o", "json");
        Assert.That(JsonNode.Parse(again.Stdout)!["csprojUpdated"]!.GetValue<bool>(), Is.False, again.ToString());
        Assert.That(JsonNode.Parse(again.Stdout)!["copiedValues"]!.GetValue<int>(), Is.Zero, again.ToString());
    }

    [Test]
    public async Task CloudPrepare_ExistingRandomId_SaysHowManyValuesWereCopied()
    {
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        File.WriteAllText(project, ProjectFile.Replace("<PropertyGroup>\n", "<PropertyGroup>\n    <UserSecretsId>5d2c1b0a-random</UserSecretsId>\n", StringComparison.Ordinal));
        Directory.CreateDirectory(Path.GetDirectoryName(SecretsPath("5d2c1b0a-random"))!);
        File.WriteAllText(SecretsPath("5d2c1b0a-random"), """{ "ConnectionStrings": { "umbracoDbDSN": "my-own" }, "Mine": "mine" }""");
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;

        CliResult result = await RunAsync("cloud", "prepare", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("  Set UserSecretsId in Site.csproj. Commit it, so your team uses the same user secrets."));
        Assert.That(result.Stdout, Does.Contain("  Copied 2 of your own values from the previous user secrets (5d2c1b0a-random)."));
    }

    [Test]
    public async Task CloudPrepare_RootDotUmbracoPointsAtAnotherProject_PullsIntoThePreparedProject()
    {
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        string other = Path.Combine(_directory, "other", "Other.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllText(other, ProjectFile);
        File.WriteAllText(Path.Combine(_directory, ".umbraco"), "[project]\nbase = \"other\"\ncsproj = \"Other.csproj\"\n");
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.IsAny<CloudCredentials>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectConfiguration("development", new Dictionary<string, string> { ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t" }));

        CliResult result = await RunAsync("cloud", "prepare", "--project", project, "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["configuration"]!.GetValue<string>(), Is.EqualTo("pulled"));
        Assert.That(CsprojUserSecretsId.Read(project), Is.EqualTo(FixedId));
        Assert.That(UserSecretsFile.Load(SecretsPath(FixedId)).Flatten()["UMBRACO_DEPLOY_API_SECRET"], Is.EqualTo("s3cr3t"));
        Assert.That(File.ReadAllText(other), Is.EqualTo(ProjectFile));
    }

    [Test]
    public async Task CloudPrepare_InvalidCsproj_WarnsNamingTheFileAndStillRestores()
    {
        // Setting up the user secrets is the last step: the project is prepared without it, as it was before a failed pull
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        File.WriteAllText(project, "<Project><PropertyGroup>s3cr3t</Project>");
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;

        CliResult result = await RunAsync("cloud", "prepare", "--no-build", "--verbose", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain(project));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
        Assert.That(_commands.Any(command => command[0] == "restore"), Is.True);
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("failed"));
        Assert.That(json["userSecretsId"], Is.Null);
    }

    [Test]
    public async Task CloudPrepare_SetUpFails_NextStepIsConfigurationConnect()
    {
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        File.WriteAllText(project, "<Project><PropertyGroup></Project>");
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;

        CliResult result = await RunAsync("cloud", "prepare", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("umbraco cloud configuration connect").And.Not.Contain("umbraco cloud configuration pull"));
    }

    [Test]
    public async Task CloudPrepare_UserSecretsOfTheNewIdCorrupt_WarnsAndStillRestores()
    {
        string project = CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        File.WriteAllText(project, ProjectFile.Replace("<PropertyGroup>\n", "<PropertyGroup>\n    <UserSecretsId>5d2c1b0a-random</UserSecretsId>\n", StringComparison.Ordinal));
        Directory.CreateDirectory(Path.GetDirectoryName(SecretsPath("5d2c1b0a-random"))!);
        File.WriteAllText(SecretsPath("5d2c1b0a-random"), """{ "Mine": "mine" }""");
        Directory.CreateDirectory(Path.GetDirectoryName(SecretsPath(FixedId))!);
        File.WriteAllText(SecretsPath(FixedId), """{ "Mine": s3cr3t""");
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;

        CliResult result = await RunAsync("cloud", "prepare", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain(SecretsPath(FixedId)));
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t"));
        Assert.That(_commands.Any(command => command[0] == "restore"), Is.True);
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["csprojUpdated"]!.GetValue<bool>(), Is.True);
        Assert.That(json["copiedValues"]!.GetValue<int>(), Is.Zero);
        Assert.That(CsprojUserSecretsId.Read(project), Is.EqualTo(FixedId));
    }

    [Test]
    public async Task Configuration_PullFails_OnlyWarns()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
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
