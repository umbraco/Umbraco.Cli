using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.UserSecrets;
using Umbraco.Cli.New;
using Umbraco.Cli.Tests.Cloud;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.New;

[TestFixture]
internal class NewCommandTests : CloudProjectCommandTestBase
{
    private const string ProjectId = "00000000-0000-0000-0000-000000000001";

    private const string FixedId = "umbraco-cloud-" + ProjectId;

    private const string DirectoryQuestion = "Where should the new Umbraco project be created?";

    /// <summary>
    /// Answers the directory question with the current directory (its first choice), so the tests that don't test it can ignore it.
    /// </summary>
    [SetUp]
    public void AnswerTheDirectoryQuestionWithTheCurrentDirectory()
        => _prompter
            .Setup(x => x.SelectAsync(DirectoryQuestion, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> choices, CancellationToken _) => choices[0]);

    [Test]
    public async Task New_CreatesTheCloudScaffoldAndAddsPackages()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--deployment-type", "git", "--add", "forms", "-o", "json", "--", "--development-database-type", "SQLite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["created"]!.GetValue<bool>(), Is.True);
        Assert.That(json["deploymentType"]!.GetValue<string>(), Is.EqualTo("git"));
        Assert.That(json["cmsVersion"]!.GetValue<string>(), Is.EqualTo("18.2.0"));
        Assert.That(json["releaseType"]!.GetValue<string>(), Is.EqualTo("STS"));
        Assert.That(json["lifecyclePhase"]!.GetValue<string>(), Is.EqualTo("active"));
        Assert.That(json["built"]!.GetValue<bool>(), Is.True);
        Assert.That(json["packages"]!.AsArray().Select(package => $"{package!["id"]} {package["version"]} {package["action"]}"), Is.EqualTo(new[]
        {
            "Umbraco.Cloud.Cms 18.0.3 added",
            "Umbraco.Cloud.StorageProviders.AzureBlob 18.0.0 added",
            "Umbraco.Deploy.Cloud 18.1.1 added",
            "Umbraco.Forms 18.1.3 added",
            "Umbraco.Forms.Deploy 18.0.1 added",
        }));

        string project = Path.Combine(_directory, "src", "MySite");
        Assert.That(File.ReadAllText(Path.Combine(_directory, ".umbraco")), Does.Contain("base = \"src/MySite\""));
        Assert.That(File.Exists(Path.Combine(_directory, "README.md")), Is.True);
        Assert.That(File.Exists(Path.Combine(_directory, "Directory.Packages.props")), Is.True);
        Assert.That(File.Exists(Path.Combine(project, "Directory.Packages.props")), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(_directory, "MySite.slnx")), Does.Contain("<File Path=\".umbraco\" />"));
        Assert.That(File.ReadAllText(Path.Combine(project, "appsettings.json")), Does.Not.Contain("UMBRACO-CLOUD"));
        Assert.That(File.Exists(Path.Combine(project, "umbraco-cloud.json")), Is.False);

        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject, Does.Contain("--package-management").And.Contain("--use-https-redirect").And.Contain("--debug:custom-hive"));
        Assert.That(newProject.SkipWhile(argument => argument != "--development-mode").Skip(1).First(), Is.EqualTo("IDEDevelopment"));
        Assert.That(newProject, Does.Contain("--minimal-gitignore").And.Not.Contain("--exclude-gitignore"));
        Assert.That(_commands.Any(command => command is ["new", "gitignore", ..]), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(project, ".gitignore")), Does.Contain("/umbraco/Deploy/deploy*"));
        Assert.That(File.ReadAllText(Path.Combine(_directory, "MySite.slnx")), Does.Contain("<File Path=\".gitignore\" />"));
        Assert.That(File.Exists(Path.Combine(_directory, ".dockerignore")), Is.False);
        Assert.That(newProject[^2..], Is.EqualTo(new[] { "--development-database-type", "SQLite" }));
        Assert.That(_commands.Select(command => command[0]), Does.Contain("restore").And.Contain("build"));
    }

    [Test]
    public async Task New_RunsDotnetWithTheTemplatesInTheirOwnHiveAndAddsTheProjectToTheSolution()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string hive = Path.Combine(_environment.CacheDirectory, "templates", "18.2.0");
        string project = Path.Combine(_directory, "src", "MySite", "MySite.csproj");
        Assert.That(_commands, Has.One.EqualTo(new[] { "new", "install", "Umbraco.Templates@18.2.0", "--debug:custom-hive", hive }));
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject, Does.Contain("--no-restore").And.Contain("--no-update-check"));
        Assert.That(newProject.SkipWhile(argument => argument != "--package-management").Skip(1).First(), Is.EqualTo("Central"));
        Assert.That(newProject.SkipWhile(argument => argument != "--debug:custom-hive").Skip(1).First(), Is.EqualTo(hive));
        Assert.That(_commands, Has.One.EqualTo(new[] { "new", "sln", "-n", "MySite", "-o", _directory, "--format", "slnx" }));
        Assert.That(_commands, Has.One.EqualTo(new[] { "sln", Path.Combine(_directory, "MySite.slnx"), "add", project }));
        Assert.That(_commands, Has.One.EqualTo(new[] { "build", project, "--no-restore" }));
        Assert.That(JsonNode.Parse(result.Stdout)!["filesWritten"]!.AsArray().Select(file => file!.GetValue<string>()), Does.Contain(Path.Combine(_directory, ".gitignore")));
    }

    [Test]
    public async Task New_EndOfLife_IsTheLifecyclePhaseInTheJsonResult()
    {
        _nuGet.Add("Umbraco.Cms", "17.0.1").Add("Umbraco.Templates", "17.8.0");
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2029, 1, 1, 0, 0, 0, TimeSpan.Zero));

        CliResult result = await RunAsync(timeProvider, "new", "--name", "Old", "--version", "17", "--allow-end-of-life", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["lifecyclePhase"]!.GetValue<string>(), Is.EqualTo("end-of-life"));
    }

    [Test]
    public async Task New_TextOutput_SaysWhichPackagesWereAdded()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--add", "forms", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("  Added Umbraco.Forms 18.1.3 (").And.Not.Contain("Skipped"));
    }

    [TestCase("backoffice", "BackofficeDevelopment")]
    [TestCase("ide", "IDEDevelopment")]
    public async Task New_DevelopmentMode_IsPassedToTheTemplate(string mode, string expected)
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--development-mode", mode, "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject.Count(argument => argument == "--development-mode"), Is.EqualTo(1));
        Assert.That(newProject.SkipWhile(argument => argument != "--development-mode").Skip(1).First(), Is.EqualTo(expected));
    }

    [TestCase("-dm", "BackofficeDevelopment")]
    [TestCase("--development-mode", "BackofficeDevelopment")]
    [TestCase("--development-mode=BackofficeDevelopment")]
    [TestCase("--development-mode:BackofficeDevelopment")]
    [TestCase("-dm=BackofficeDevelopment")]
    public async Task New_DevelopmentModeInTemplateOptions_WinsOverTheDefault(params string[] templateOptions)
    {
        CliResult result = await RunAsync(["new", "--name", "MySite", "--no-build", "--", .. templateOptions]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject[..^templateOptions.Length], Does.Not.Contain("--development-mode"));
        Assert.That(newProject[^templateOptions.Length..], Is.EqualTo(templateOptions));
    }

    [Test]
    public async Task New_Cloud_TextOutput_RecommendsARunBeforePublishingButNotDeployInit()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("Run the project locally first").And.Contain("umbraco cloud artifacts create --project").And.Contain("--artifact-id").And.Not.Contain("dotnet publish"));

        // Umbraco Cloud provisions the ApiSecret and the environments (ADR 0008), so there's nothing for deploy init to set
        Assert.That(result.Stdout, Does.Not.Contain("umbraco deploy init"));
    }

    [Test]
    public async Task Text_UsesPathsRelativeToTheCurrentDirectory()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build");

        Assert.That(result.Stdout, Does.Contain(Path.Combine("src", "MySite", "MySite.csproj")));
        Assert.That(result.Stdout, Does.Not.Contain(_directory));
    }

    [Test]
    public async Task Text_SummarisesTheWrittenFiles()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build");

        Assert.That(result.Stdout, Does.Contain("Wrote 6 files (--verbose lists them)."));
        Assert.That(result.Stdout.Split('\n').Select(line => line.TrimEnd('\r')), Has.None.StartsWith("  Wrote src"));
    }

    [Test]
    public void Text_SummarisesASingleWrittenFileInTheSingular()
    {
        NewResult single = PulledResult() with { FilesWritten = ["/repo/.umbraco"] };

        string text = NewText.Format(single, [], "/repo", previousUserSecretsId: null);

        Assert.That(text, Does.Contain("  Wrote 1 file (--verbose lists them)."));
    }

    [Test]
    public async Task Verbose_ListsTheWrittenFiles()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build", "--verbose");

        Assert.That(result.Stderr, Does.Contain("Wrote src"));
        Assert.That(result.Stderr, Does.Not.Contain("Wrote " + _directory));
    }

    [Test]
    public async Task Text_OnPremisesDeploy_RunLocallyComesBeforeDeployInit()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "false", "--add", "deploy", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        int run = result.Stdout.IndexOf("dotnet run", StringComparison.Ordinal);
        Assert.That(run, Is.GreaterThanOrEqualTo(0));
        Assert.That(run, Is.LessThan(result.Stdout.IndexOf("umbraco deploy init", StringComparison.Ordinal)));
    }

    [Test]
    public async Task Text_ConfigurationConnectStep_PointsAtTheProject()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build");

        Assert.That(result.Stdout, Does.Contain("umbraco cloud configuration connect --project \"src"));
    }

    [Test]
    public void Text_SavedKey_NamesTheCredentialsFileNotTheKey()
    {
        NewResult saved = PulledResult() with { CredentialsFile = "/home/me/.umbraco/credentials.json" };

        string text = NewText.Format(saved, [], "/repo", previousUserSecretsId: null);

        Assert.That(text, Does.Contain("  Saved the CI/CD API key to /home/me/.umbraco/credentials.json."));
    }

    [Test]
    public void Text_ListsTheProductsNextStepsWithTheProjectPath()
    {
        string project = Path.Combine("src", "MySite", "MySite.csproj");
        ProductCatalog.Product deploy = ProductCatalog.LoadEmbedded().FindProduct("deploy")!;

        string text = NewText.Format(PulledResult() with { Cloud = false }, [deploy], "/repo", previousUserSecretsId: null);

        Assert.That(text, Does.EndWith(string.Join(Environment.NewLine,
            "Next steps:",
            "  1. Run the project locally first, so Umbraco installs and Umbraco Deploy writes the schema to umbraco/Deploy/Revision:",
            $"       dotnet run --project \"{project}\"",
            "  2. Configure the environments to transfer content between with Umbraco Deploy, and set its ApiSecret:",
            $"       umbraco deploy init --project \"{project}\"")));
    }

    [Test]
    public void Text_CloudDeploy_ListsTheCloudNextSteps()
    {
        string project = Path.Combine("src", "MySite", "MySite.csproj");
        ProductCatalog.Product deploy = ProductCatalog.LoadEmbedded().FindProduct("deploy")!;

        string text = NewText.Format(PulledResult(), [deploy], "/repo", previousUserSecretsId: null);

        Assert.That(text, Does.Contain(string.Join(Environment.NewLine,
            "  1. Run the project locally first, so Umbraco installs and Umbraco Deploy writes the schema to umbraco/Deploy/Revision:",
            $"       dotnet run --project \"{project}\"",
            "  2. Publish, upload and deploy the site")));
        Assert.That(text, Does.Not.Contain("umbraco deploy init"));
    }

    [Test]
    public void Text_WithoutProductNextSteps_SuggestsARun()
    {
        string project = Path.Combine("src", "MySite", "MySite.csproj");
        ProductCatalog.Product forms = ProductCatalog.LoadEmbedded().FindProduct("forms")!;

        string text = NewText.Format(PulledResult(), [forms], "/repo", previousUserSecretsId: null);

        Assert.That(text, Does.Contain(string.Join(Environment.NewLine,
            "  1. Run the project locally, so Umbraco installs:",
            $"       dotnet run --project \"{project}\"",
            "  2. Publish, upload and deploy the site")));
        Assert.That(text, Does.Not.Contain("umbraco deploy init"));
    }

    [Test]
    public async Task New_ArtifactDeployment_IsTheDefaultAndHasNoDotUmbracoOrReadme()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["deploymentType"]!.GetValue<string>(), Is.EqualTo("artifact"));
        Assert.That(File.Exists(Path.Combine(_directory, ".umbraco")), Is.False);
        Assert.That(File.Exists(Path.Combine(_directory, "README.md")), Is.False);
        Assert.That(File.Exists(Path.Combine(_directory, "NuGet.config")), Is.False);
        string solution = File.ReadAllText(Path.Combine(_directory, "MySite.slnx"));
        Assert.That(solution, Does.Not.Contain(".umbraco").And.Not.Contain("README.md"));
    }

    [Test]
    public async Task New_DeploymentTypeArtifact_IsAccepted()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--deployment-type", "artifact", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["deploymentType"]!.GetValue<string>(), Is.EqualTo("artifact"));
    }

    [Test]
    public async Task New_OutputText_IsAccepted()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "-o", "text");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("Created the Umbraco project"));
    }

    [Test]
    public async Task New_TextOutput_ShowsTheNextStepsForTheDeploymentType()
    {
        UseSubdirectory("a");
        CliResult artifact = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build");
        UseSubdirectory("g");
        CliResult git = await RunAsync("new", "--name", "MySite", "--deployment-type", "git", "--no-build");

        Assert.That(artifact.Stdout, Does.Contain("umbraco cloud artifacts create --project").And.Contain("--artifact-id").And.Not.Contain("Git deployment").And.Not.Contain("dotnet publish"));
        Assert.That(git.Stdout, Does.Contain("Git deployment").And.Contain("artifacts create --path").And.Contain("--artifact-id").And.Not.Contain("dotnet publish"));
    }

    [Test]
    public async Task New_ExcludeGitignore_CreatesNoGitignoreFiles()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--exclude-gitignore", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject, Does.Contain("--exclude-gitignore").And.Not.Contain("--minimal-gitignore"));
        Assert.That(_commands.Any(command => command is ["new", "gitignore", ..]), Is.False);
        Assert.That(File.Exists(Path.Combine(_directory, ".gitignore")), Is.False);
        Assert.That(File.Exists(Path.Combine(_directory, "src", "MySite", ".gitignore")), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(_directory, "MySite.slnx")), Does.Not.Contain(".gitignore"));
    }

    [Test]
    public async Task New_ExistingGitignore_IsAConflictUnlessExcluded()
    {
        File.WriteAllText(Path.Combine(_directory, ".gitignore"), "mine");

        CliResult conflict = await RunAsync("new", "--name", "MySite", "--no-build");
        CliResult excluded = await RunAsync("new", "--name", "MySite", "--exclude-gitignore", "--no-build");

        Assert.That(conflict.ExitCode, Is.EqualTo(ExitCodes.Usage), conflict.ToString());
        Assert.That(conflict.Stderr, Does.Contain(".gitignore"));
        Assert.That(excluded.ExitCode, Is.EqualTo(ExitCodes.Success), excluded.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_directory, ".gitignore")), Is.EqualTo("mine"));
    }

    [Test]
    public async Task New_ReusesTheCachedTemplate()
    {
        UseSubdirectory("a");
        await RunAsync("new", "--name", "First", "--no-build");
        UseSubdirectory("b");
        await RunAsync("new", "--name", "Second", "--no-build");

        Assert.That(_commands.Count(command => command[0] == "new" && command[1] == "install"), Is.EqualTo(1));
    }

    [Test]
    public async Task New_Lts_UsesTheNewestLtsVersion()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--version", "lts", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["cmsVersion"]!.GetValue<string>(), Is.EqualTo("17.7.0"));
    }

    [Test]
    public async Task New_EndOfLife_IsRefusedUnlessAllowed()
    {
        _nuGet.Add("Umbraco.Cms", "17.0.1").Add("Umbraco.Templates", "17.8.0");
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2029, 1, 1, 0, 0, 0, TimeSpan.Zero));

        UseSubdirectory("a");
        CliResult refused = await RunAsync(timeProvider, "new", "--name", "Old", "--version", "17");
        UseSubdirectory("b");
        CliResult allowed = await RunAsync(timeProvider, "new", "--name", "Old", "--version", "17", "--allow-end-of-life", "--no-build");

        Assert.That(refused.ExitCode, Is.EqualTo(ExitCodes.Usage), refused.ToString());
        Assert.That(refused.Stderr, Does.Contain("end-of-life"));
        Assert.That(allowed.ExitCode, Is.EqualTo(ExitCodes.Success), allowed.ToString());
        Assert.That(allowed.Stderr, Does.Contain("warning: Umbraco 17 is end-of-life"));
    }

    [Test]
    public async Task New_DirectoryWithFilesItWouldCreate_ReturnsUsageExitCode()
    {
        File.WriteAllText(Path.Combine(_directory, "Directory.Packages.props"), "x");
        Directory.CreateDirectory(Path.Combine(_directory, "src", "MySite"));

        CliResult result = await RunAsync("new", "--name", "MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("already contains").And.Contain("Directory.Packages.props").And.Contain("MySite").And.Contain("Run umbraco new in a directory without these files."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task Cloud_IncludedProductWithoutACompatibleVersion_FailsBeforeWritingAnything()
    {
        // No Umbraco.Forms for Umbraco 18, as when a CMS prerelease ships before the matching Forms one
        _nuGet = new FakeNuGetClient()
            .Add("Umbraco.Cms", "18.0.0", new DateTimeOffset(2026, 6, 25, 0, 0, 0, TimeSpan.Zero))
            .Add("Umbraco.Templates", "18.2.0")
            .Add("Umbraco.Cloud.Cms", "18.0.3", dependencies: "Umbraco.Cms.Core [18.0.0, 19.0.0)")
            .Add("Umbraco.Cloud.StorageProviders.AzureBlob", "18.0.0")
            .Add("Umbraco.Deploy.Cloud", "18.1.1")
            .Add("Umbraco.Forms", "17.5.2")
            .Add("Umbraco.Forms.Deploy", "18.0.1");

        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No version of Umbraco.Forms is compatible with Umbraco 18.2.0."));
        Assert.That(_commands, Is.Empty);
        Assert.That(Directory.EnumerateFileSystemEntries(_directory), Is.Empty);
    }

    [Test]
    public async Task New_DirectoryWithOtherFiles_IsAllowed()
    {
        File.WriteAllText(Path.Combine(_directory, "setup.ps1"), "x");
        Directory.CreateDirectory(Path.Combine(_directory, "nupkg"));

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_directory, "setup.ps1")), Is.EqualTo("x"));
    }

    [Test]
    public async Task DirectoryOption_CreatesTheRepositoryInThatDirectory()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", Path.Combine("sites", "MySite"), "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string root = Path.Combine(_directory, "sites", "MySite");
        Assert.That(JsonNode.Parse(result.Stdout)!["repositoryRoot"]!.GetValue<string>(), Is.EqualTo(root));
        Assert.That(File.Exists(Path.Combine(root, "MySite.slnx")), Is.True);
        Assert.That(File.Exists(Path.Combine(root, "src", "MySite", "appsettings.json")), Is.True);
        Assert.That(File.Exists(Path.Combine(_directory, "MySite.slnx")), Is.False);
    }

    [Test]
    public async Task DirectoryOption_WithAProjectFile_ReturnsUsageExitCode()
    {
        string existing = Path.Combine(_directory, "existing");
        Directory.CreateDirectory(existing);
        File.WriteAllText(Path.Combine(existing, "Library.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", "existing");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"'{existing}' already contains a project (Library.csproj)."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task DirectoryOption_WithFilesItWouldCreate_ReturnsUsageExitCode()
    {
        string existing = Path.Combine(_directory, "existing");
        Directory.CreateDirectory(existing);
        File.WriteAllText(Path.Combine(existing, "MySite.slnx"), "x");

        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", "existing");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"'{existing}' already contains").And.Contain("MySite.slnx"));
        Assert.That(_commands, Is.Empty);
    }

    [TestCase("")]
    [TestCase("a")]
    public async Task DirectoryOption_InsideADirectoryWithAProjectFile_ReturnsUsageExitCode(string between)
    {
        // The project's default **/*.cs glob would compile the new project's files
        string library = Path.Combine(_directory, between);
        Directory.CreateDirectory(library);
        File.WriteAllText(Path.Combine(library, "Library.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", Path.Combine(between, "MySite"));

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"'{Path.TrimEndingDirectorySeparator(library)}' contains a project (Library.csproj), whose build would include the new project's files."));
        Assert.That(result.Stderr, Does.Contain("Use a --directory outside it."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task DirectoryOption_OutsideTheCurrentDirectoryWithAProjectFile_IsAllowed()
    {
        UseSubdirectory("library");
        File.WriteAllText(Path.Combine(_directory, "library", "Library.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", Path.Combine("..", "MySite"), "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_directory, "MySite", "MySite.slnx")), Is.True);
    }

    [Test]
    public async Task DirectoryOption_ParentIsAFile_ReturnsUsageExitCode()
    {
        File.WriteAllText(Path.Combine(_directory, "notes.txt"), "x");

        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", Path.Combine("notes.txt", "MySite"));

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"'{Path.Combine(_directory, "notes.txt")}' is a file, not a directory."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task Interactive_NewDirectoryChoice_FileWithTheName_FailsBeforeTheOtherPrompts()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        File.WriteAllText(Path.Combine(_directory, "MySite"), "x");
        _prompter
            .Setup(x => x.SelectAsync(DirectoryQuestion, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> choices, CancellationToken _) => choices[1]);

        // Only the directory question is set up, so the strict mock fails the run if the version, Cloud or Products prompt is asked
        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"'{Path.Combine(_directory, "MySite")}' is a file, not a directory."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task DirectoryOption_TextOutput_FirstGoesToTheNewDirectory()
    {
        string root = Path.Combine("sites", "MySite");

        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", root, "--cloud", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        // The headline is relative to the current directory, the next steps to the new directory they start by going to
        Assert.That(result.Stdout, Does.Contain($"Created the Umbraco project {Path.Combine(root, "src", "MySite", "MySite.csproj")} "));
        Assert.That(result.Stdout, Does.Contain($"  1. Go to the new project's directory:{Environment.NewLine}       cd \"{root}\""));
        string nextSteps = result.Stdout[result.Stdout.IndexOf("Next steps:", StringComparison.Ordinal)..];
        Assert.That(nextSteps, Does.Contain($"--project \"{Path.Combine("src", "MySite")}").And.Not.Contain(Path.Combine(root, "src")));
    }

    [Test]
    public async Task TextOutput_InTheCurrentDirectory_HasNoGoToStep()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Not.Contain("Go to the new project's directory"));
    }

    [Test]
    public async Task DirectoryOption_IsAFile_ReturnsUsageExitCode()
    {
        File.WriteAllText(Path.Combine(_directory, "MySite"), "x");

        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", "MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"'{Path.Combine(_directory, "MySite")}' is a file, not a directory."));
        Assert.That(_commands, Is.Empty);
    }

    [TestCase("")]
    [TestCase(" ")]
    public async Task DirectoryOption_Empty_ReturnsUsageExitCode(string directory)
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", directory);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--directory needs a path."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task Interactive_InvalidName_FailsBeforeTheDirectoryQuestion()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;

        // A new directory named after it would be outside the current directory
        CliResult result = await RunAsync("new", "--name", "../MySite", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("'../MySite' is not a valid project name."));
        Assert.That(_prompter.Invocations, Is.Empty);
    }

    [Test]
    public async Task DirectoryOption_Interactive_SkipsTheDirectoryQuestion()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;

        CliResult result = await RunAsync("new", "--name", "MySite", "--directory", "MySite", "--version", "18", "--cloud", "false", "--add", "none", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_directory, "MySite", "MySite.slnx")), Is.True);
        _prompter.Verify(x => x.SelectAsync(DirectoryQuestion, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task Interactive_CurrentDirectoryChoice_CreatesTheProjectInTheCurrentDirectory()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;

        // The directory question is answered with its first choice by the fixture's set-up
        CliResult result = await RunAsync("new", "--name", "MySite", "--version", "18", "--cloud", "false", "--add", "none", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_directory, "MySite.slnx")), Is.True);
        _prompter.Verify(x => x.SelectAsync(DirectoryQuestion, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Interactive_NewDirectoryChoice_AfterTheName_CreatesTheProjectInADirectoryNamedAfterIt()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        var sequence = new MockSequence();
        _prompter
            .InSequence(sequence)
            .Setup(x => x.AskAsync(It.Is<string>(question => question.EndsWith("Name of the new Umbraco project:")), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("MySite");
        _prompter
            .InSequence(sequence)
            .Setup(x => x.SelectAsync(DirectoryQuestion, It.Is<IReadOnlyList<string>>(choices => choices.SequenceEqual(new[] { "In the current directory", "In a new directory named MySite" })), It.IsAny<CancellationToken>()))
            .ReturnsAsync("In a new directory named MySite");

        CliResult result = await RunAsync("new", "--version", "18", "--cloud", "false", "--add", "none", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_directory, "MySite", "MySite.slnx")), Is.True);
        Assert.That(File.Exists(Path.Combine(_directory, "MySite.slnx")), Is.False);
    }

    [Test]
    public async Task Interactive_NewDirectoryWithFilesItWouldCreate_FailsBeforeTheOtherPrompts()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        Directory.CreateDirectory(Path.Combine(_directory, "MySite"));
        File.WriteAllText(Path.Combine(_directory, "MySite", "Directory.Packages.props"), "x");
        _prompter
            .Setup(x => x.SelectAsync(DirectoryQuestion, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> choices, CancellationToken _) => choices[1]);

        // Only the directory question is set up, so the strict mock fails the run if the version, Cloud or Products prompt is asked
        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("already contains Directory.Packages.props"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task New_Interactive_PromptsForTheVersionAndProducts()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter
            .Setup(x => x.SelectAsync("Which Umbraco version?", It.Is<IReadOnlyList<string>>(choices => choices.Count == 2 && choices[0].StartsWith("Umbraco 18.2.0 (STS")), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> choices, CancellationToken _) => choices[1]);
        _prompter.Setup(x => x.ConfirmAsync("Will it be hosted on Umbraco Cloud?", true, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _prompter
            .Setup(x => x.SelectManyAsync(It.IsAny<string>(), It.Is<IReadOnlyList<string>>(choices => choices.SequenceEqual(new[] { "Umbraco Deploy (deploy)", "Umbraco Forms (forms)" })), It.IsAny<CancellationToken>()))
            .ReturnsAsync(["Umbraco Deploy (deploy)", "Umbraco Forms (forms)"]);

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["cmsVersion"]!.GetValue<string>(), Is.EqualTo("17.7.0"));
        Assert.That(PackageIds(json), Is.EqualTo(new[] { "Umbraco.Deploy.OnPrem", "Umbraco.Forms", "Umbraco.Forms.Deploy" }));
    }

    [Test]
    public async Task Interactive_Cloud_SkipsTheProductsPromptAndAddsForms()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter.Setup(x => x.ConfirmAsync("Will it be hosted on Umbraco Cloud?", true, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SetUpEmptyProjectId();

        // No SelectManyAsync is set up, so the strict mock fails the run if the Products are asked for: Cloud includes Deploy and Forms
        CliResult result = await RunAsync("new", "--name", "MySite", "--version", "18", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(PackageIds(JsonNode.Parse(result.Stdout)!), Does.Contain("Umbraco.Deploy.Cloud").And.Contain("Umbraco.Forms").And.Contain("Umbraco.Forms.Deploy"));
    }

    [Test]
    public async Task NotCloud_CreatesAPlainProject()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "false", "--add", "forms", "-o", "json", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["cloud"]!.GetValue<bool>(), Is.False);
        Assert.That(json["deploymentType"], Is.Null);
        Assert.That(PackageIds(json), Is.EqualTo(new[] { "Umbraco.Forms" }));

        // Without Cloud the user secrets aren't set up, so its properties are left out
        Assert.That(json["configuration"], Is.Null);
        Assert.That(json["configurationEnvironment"], Is.Null);
        Assert.That(json["userSecretsId"], Is.Null);
        Assert.That(json["csprojUpdated"], Is.Null);
        Assert.That(json["copiedValues"], Is.Null);

        string project = Path.Combine(_directory, "src", "MySite");
        Assert.That(File.Exists(Path.Combine(_directory, "MySite.slnx")), Is.True);
        Assert.That(File.Exists(Path.Combine(_directory, "Directory.Packages.props")), Is.True);
        Assert.That(File.Exists(Path.Combine(project, "appsettings.Staging.json")), Is.False);
        Assert.That(File.Exists(Path.Combine(project, "appsettings.Production.json")), Is.False);
        Assert.That(File.Exists(Path.Combine(_directory, "README.md")), Is.False);
        Assert.That(File.Exists(Path.Combine(_directory, ".umbraco")), Is.False);
        Assert.That(File.Exists(Path.Combine(project, "umbraco-cloud.json")), Is.False);

        // The fake template writes no project .gitignore, so it only exists when a Product appends its rules: Forms has none, and Deploy isn't there
        string gitignore = Path.Combine(project, ".gitignore");
        Assert.That(File.Exists(gitignore), Is.False);
        Assert.That(File.Exists(gitignore) ? File.ReadAllText(gitignore) : string.Empty, Does.Not.Contain("/umbraco/Deploy/deploy*"));

        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject, Does.Not.Contain("--no-nodes-view-path"));
        Assert.That(_commands.Select(command => command[0]), Does.Contain("restore").And.Not.Contain("build"));
    }

    [Test]
    public async Task NonInteractive_WithoutCloudOption_IsNotCloud()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["cloud"]!.GetValue<bool>(), Is.False);
    }

    [TestCase]
    [TestCase("--add", "forms")]
    [TestCase("--add", "FORMS")]
    [TestCase("--add", "none")]
    public async Task Cloud_InstallsDeployAndFormsWithoutAsking(params string[] add)
    {
        CliResult result = await RunAsync(["new", "--name", "MySite", "--cloud", .. add, "-o", "json", "--no-build"]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(PackageIds(JsonNode.Parse(result.Stdout)!), Is.EqualTo(new[]
        {
            "Umbraco.Cloud.Cms",
            "Umbraco.Cloud.StorageProviders.AzureBlob",
            "Umbraco.Deploy.Cloud",
            "Umbraco.Forms",
            "Umbraco.Forms.Deploy",
        }));
    }

    [Test]
    public async Task Cloud_ProductTemplateOptions_ComeBeforeTheUsersTemplateOptions()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build", "--", "--development-database-type", "SQLite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject[^4..], Is.EqualTo(new[] { "--no-nodes-view-path", "~/umbraco/UmbracoWebsite/Deploy/NoNodes.cshtml", "--development-database-type", "SQLite" }));
    }

    [Test]
    public async Task CloudFlagBeforeAnotherOption_IsTrue()
    {
        CliResult result = await RunAsync("new", "--cloud", "--name", "MySite", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["cloud"]!.GetValue<bool>(), Is.True);
        Assert.That(File.Exists(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.True);
    }

    [TestCase("true", true)]
    [TestCase("false", false)]
    public async Task CloudValue_IsUsed(string value, bool expected)
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", value, "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["cloud"]!.GetValue<bool>(), Is.EqualTo(expected));
    }

    [Test]
    public async Task DeploymentType_ImpliesCloud()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--deployment-type", "git", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["cloud"]!.GetValue<bool>(), Is.True);
        Assert.That(File.Exists(Path.Combine(_directory, ".umbraco")), Is.True);
    }

    [Test]
    public async Task CloudFalseWithDeploymentType_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "false", "--deployment-type", "git", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--deployment-type can only be used for an Umbraco Cloud project."));
        Assert.That(_commands, Is.Empty);
    }

    [TestCase("deploy")]
    [TestCase("Deploy")]
    public async Task NotCloud_AddDeploy_InstallsDeployOnPremisesWithItsExtras(string key)
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "false", "--add", key, "-o", "json", "--no-build", "--", "--development-database-type", "SQLite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(PackageIds(JsonNode.Parse(result.Stdout)!), Is.EqualTo(new[] { "Umbraco.Deploy.OnPrem" }));
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject[^4..], Is.EqualTo(new[] { "--no-nodes-view-path", "~/umbraco/UmbracoWebsite/Deploy/NoNodes.cshtml", "--development-database-type", "SQLite" }));
        Assert.That(File.ReadAllText(Path.Combine(_directory, "src", "MySite", ".gitignore")), Does.Contain("/umbraco/Deploy/deploy*"));
        Assert.That(File.Exists(Path.Combine(_directory, "src", "MySite", "appsettings.Production.json")), Is.False);
    }

    [Test]
    public async Task Cloud_AddDeploy_InstallsDeployCloudOnly()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--add", "deploy", "-o", "json", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(PackageIds(JsonNode.Parse(result.Stdout)!), Does.Contain("Umbraco.Deploy.Cloud").And.Not.Contain("Umbraco.Deploy.OnPrem"));
    }

    [Test]
    public async Task AddNoneWithAnotherProduct_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--add", "none", "--add", "forms", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--add none can't be combined with other products."));
        Assert.That(_commands, Is.Empty);
    }

    [TestCase("none")]
    [TestCase("NONE")]
    public async Task AddNone_Interactive_SkipsTheProductsPrompt(string none)
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        // Without Cloud, as Cloud skips the Products prompt anyway
        _prompter.Setup(x => x.ConfirmAsync("Will it be hosted on Umbraco Cloud?", true, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        // No SelectManyAsync is set up, so the strict mock fails the run if the Products are asked for
        CliResult result = await RunAsync("new", "--name", "MySite", "--version", "18", "--add", none, "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(PackageIds(JsonNode.Parse(result.Stdout)!), Is.Empty);
    }

    [Test]
    public async Task Interactive_AsksCloudThenProducts()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        var sequence = new MockSequence();
        _prompter
            .InSequence(sequence)
            .Setup(x => x.SelectAsync("Which Umbraco version?", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> choices, CancellationToken _) => choices[0]);
        _prompter
            .InSequence(sequence)
            .Setup(x => x.ConfirmAsync("Will it be hosted on Umbraco Cloud?", true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _prompter
            .InSequence(sequence)
            .Setup(x => x.SelectManyAsync("Which Umbraco Products should be added?", It.Is<IReadOnlyList<string>>(choices => choices.SequenceEqual(new[] { "Umbraco Deploy (deploy)", "Umbraco Forms (forms)" })), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["cloud"]!.GetValue<bool>(), Is.False);
        _prompter.Verify(x => x.SelectAsync("Which Umbraco version?", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Once);
        _prompter.Verify(x => x.ConfirmAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
        _prompter.Verify(x => x.SelectManyAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase("--cloud")]
    [TestCase("--deployment-type", "git")]
    public async Task Interactive_CloudOrDeploymentTypeOption_SkipsTheCloudPrompt(params string[] cloudOptions)
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;

        // Only the project ID (left empty) is set up, so the strict mock fails the run if the Cloud question or any other prompt is asked
        SetUpEmptyProjectId();
        CliResult result = await RunAsync(["new", "--name", "MySite", "--version", "18", "--add", "none", .. cloudOptions, "--no-build", "--no-progress", "-o", "json"]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["cloud"]!.GetValue<bool>(), Is.True);
        _prompter.Verify(x => x.ConfirmAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase]
    [TestCase("--deployment-type", "git")]
    public async Task Interactive_ConflictingTarget_FailsBeforeTheOtherPrompts(params string[] options)
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        // A conflict in either case: Directory.Packages.props is always created, .umbraco only for a Git deployment
        File.WriteAllText(Path.Combine(_directory, options.Length == 0 ? "Directory.Packages.props" : ".umbraco"), "x");

        // Only the directory question is set up, so the strict mock fails the run if the version, Cloud or Products prompt is asked
        CliResult result = await RunAsync(["new", "--name", "MySite", .. options, "--no-build", "--no-progress"]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("already contains").And.Contain(options.Length == 0 ? "Directory.Packages.props" : ".umbraco"));
        Assert.That(_prompter.Invocations.Select(invocation => invocation.Arguments[0]), Is.EqualTo(new[] { DirectoryQuestion }));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task Interactive_CancelledAtTheProductsPrompt_WritesNothing()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter
            .Setup(x => x.SelectAsync("Which Umbraco version?", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> choices, CancellationToken _) => choices[0]);
        // Without Cloud, as Cloud doesn't ask for the Products
        _prompter.Setup(x => x.ConfirmAsync("Will it be hosted on Umbraco Cloud?", true, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _prompter
            .Setup(x => x.SelectManyAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new OperationCanceledException());
        string[] before = Directory.GetFileSystemEntries(_directory);

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.Not.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_commands, Is.Empty);
        Assert.That(Directory.GetFileSystemEntries(_directory), Is.EquivalentTo(before));
    }

    [Test]
    public async Task NotCloud_WithCloudVariables_WarnsAndDoesNotSetUpUserSecrets()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";

        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "false", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("isn't for Umbraco Cloud, so it was ignored").And.Contain("Use --cloud"));
        Assert.That(CsprojUserSecretsId.Read(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.Null);
        Assert.That(_cloudApi.Invocations, Is.Empty, "no request is made to Umbraco Cloud");
        Assert.That(JsonNode.Parse(result.Stdout)!["configuration"], Is.Null);
        Assert.That(result.ToString(), Does.Not.Contain("key-1"));
    }

    [Test]
    public async Task NotCloud_TextOutput_HasNoCloudSteps()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "false", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("Created the Umbraco project"));
        Assert.That(result.Stdout, Does.Not.Contain("Umbraco Cloud").And.Not.Contain("umbraco deploy init").And.Not.Contain("umbraco cloud"));
        Assert.That(result.Stdout, Does.Contain("1. Run the project locally, so Umbraco installs:"));
    }

    [Test]
    public async Task UnknownProduct_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--add", "commerce");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Use --add with one of: deploy, forms."));
    }

    [Test]
    public async Task NoNameAndNotInteractive_ReturnsUsageExitCodeSuggestingName()
    {
        CliResult result = await RunAsync("new");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("The new Umbraco project needs a name."));
        Assert.That(result.Stderr, Does.Contain("Use --name to name the new Umbraco project."));
        Assert.That(result.Stderr, Does.Not.Contain("No project file"));
    }

    [Test]
    public async Task New_DirectoryWithAProjectFile_ReturnsUsageExitCodeSuggestingAnEmptyDirectory()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("new", "--name", "MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Run umbraco new in an empty directory.").And.Not.Contain("prepare"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task New_DirectoryWithAnotherProjectFile_DoesNotCallItAnUmbracoProject()
    {
        // new doesn't check the project's references, so a class library is refused without being called an Umbraco project
        File.WriteAllText(Path.Combine(_directory, "Library.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        CliResult result = await RunAsync("new", "--name", "MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("already contains a project (Library.csproj)."));
        Assert.That(result.Stderr, Does.Contain("Run umbraco new in an empty directory.").And.Not.Contain("prepare"));
        Assert.That(result.Stderr, Does.Not.Contain("already contains an Umbraco project"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task New_DirectoryWithAProjectFile_Interactive_FailsBeforeAnyPrompt()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("new");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Run umbraco new in an empty directory.").And.Not.Contain("prepare"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task New_OutputOption_IsTheOutputFormat()
    {
        CliResult invalid = await RunAsync("new", "--name", "MySite", "--output", "a");
        CliResult json = await RunAsync("new", "--name", "MySite", "--no-build", "-o", "json");

        Assert.That(invalid.ExitCode, Is.EqualTo(ExitCodes.Usage), invalid.ToString());
        Assert.That(json.ExitCode, Is.EqualTo(ExitCodes.Success), json.ToString());
        Assert.That(JsonNode.Parse(json.Stdout)!["created"]!.GetValue<bool>(), Is.True);
    }

    [TestCase("--my-secret", "hunter2")]
    [TestCase("--my-secret=hunter2")]
    [TestCase("--my-secret:hunter2")]
    [TestCase("-pHunter2")]
    [TestCase("--api-key", "-hunter2")]
    [TestCase("--api-key", "-oHunter2")]
    [TestCase("--api-key", "@hunter2")]
    [TestCase("--cloud", "hunter2")]
    public async Task TokensBeforeDoubleDash_AreRefusedWithoutEchoingValues(params string[] tokens)
    {
        CliResult result = await RunAsync(["new", "--name", "MySite", "--no-build", .. tokens]);
        CliResult json = await RunAsync(["new", "--name", "MySite", "--no-build", "-o", "json", .. tokens]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Options for 'dotnet new umbraco' go after --"));
        Assert.That(result.ToString(), Does.Not.Contain("hunter2").IgnoreCase);
        Assert.That(json.ExitCode, Is.EqualTo(ExitCodes.Usage), json.ToString());
        Assert.That(json.ToString(), Does.Not.Contain("hunter2").IgnoreCase);
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task TokensBeforeDoubleDash_AreRefusedEvenWithTokensAfterIt()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--my-secret", "hunter2", "--", "--development-database-type", "SQLite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown option --my-secret."));
        Assert.That(result.ToString(), Does.Not.Contain("hunter2").IgnoreCase);
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task Typo_IsNamed()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--nme", "typo");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown option --nme. Options for 'dotnet new umbraco' go after --, e.g. umbraco new --name MySite -- --development-database-type SQLite."));
        Assert.That(result.Stderr, Does.Not.Contain("typo"));
        Assert.That(result.Stderr, Does.Not.Contain("prepare"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task SeveralUnknownOptions_AreNamedTogether()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--a", "x", "--b", "y");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown options --a, --b. Options for 'dotnet new umbraco' go after --"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task RepeatedUnknownOption_IsNamedOnce()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--a", "x", "--a", "y");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown option --a. Options for 'dotnet new umbraco' go after --"));
        Assert.That(result.Stderr, Does.Not.Contain("--a, --a"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task ProjectOption_IsAnUnknownOptionWithoutEchoingThePath()
    {
        CreateExistingProject(Path.Combine("src", "Site"), ("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("new", "--project", "src/Site");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown option --project."));
        Assert.That(result.Stderr, Does.Not.Contain("prepare"));
        Assert.That(result.Stderr, Does.Not.Contain("src/Site").And.Not.Contain(Path.Combine("src", "Site")));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task CloudInit_IsAnUnknownCommand()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task NoSafeName_SaysThereAreUnknownOptions()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "-pHunter2");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown options before --. Options for 'dotnet new umbraco' go after --, e.g. umbraco new --name MySite -- --development-database-type SQLite."));
    }

    [TestCase("-o", "elsewhere")]
    [TestCase("--output", "elsewhere")]
    [TestCase("-n", "Other")]
    [TestCase("--name=Other")]
    public async Task ReservedTemplateOptions_AreRefused(params string[] tokens)
    {
        CliResult result = await RunAsync(["new", "--name", "MySite", "--no-build", "--", .. tokens]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"{tokens[0].Split('=')[0]} can't be passed to 'dotnet new umbraco'."));
        Assert.That(result.Stderr, Does.Contain("Use --name for the project name, and run umbraco new in the directory to create it in."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task NameWithEquals_IsTheName()
    {
        CliResult result = await RunAsync("new", "--name=MySite", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.True);
    }

    [Test]
    public async Task SecondDoubleDash_IsForwarded()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--", "--a", "--", "--b");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject[^3..], Is.EqualTo(new[] { "--a", "--", "--b" }));
    }

    [Test]
    public async Task ResponseFileAfterDoubleDash_IsForwardedAsIs()
    {
        string responseFile = Path.Combine(_directory, "file");
        File.WriteAllText(responseFile, "--development-database-type SQLite");

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--", $"@{responseFile}");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject[^1], Is.EqualTo($"@{responseFile}"));
        Assert.That(newProject, Does.Not.Contain("SQLite"));
    }

    [Test]
    public async Task ResponseFileBeforeDoubleDash_IsNotRead()
    {
        string responseFile = Path.Combine(_directory, "file");
        File.WriteAllText(responseFile, "--from-the-file value-from-the-file");

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", $"@{responseFile}");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown options before --."));
        Assert.That(result.ToString(), Does.Not.Contain("from-the-file"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task Help_ShowsOnlyNewOptions()
    {
        CliResult result = await RunAsync("new", "--help");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("--name").And.Contain("--directory").And.Contain("--version").And.Contain("--development-mode").And.Contain("--exclude-gitignore").And.Contain("--allow-end-of-life"));
        Assert.That(result.Stdout, Does.Contain("--project-id").And.Not.Match("--project(?!-id)"));
        Assert.That(result.Stdout, Does.Contain("The format of the command result").And.Not.Contain("The repository root"));
    }

    [Test]
    public async Task Help_HasNoIdentityOptions()
    {
        CliResult result = await RunAsync("new", "--help");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Not.Contain("--identity-client"));
    }

    [Test]
    public async Task New_WritesNoUmbracoCloudJsonOrLicences()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--add", "forms", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string project = Path.Combine(_directory, "src", "MySite");
        Assert.That(File.Exists(Path.Combine(project, "umbraco-cloud.json")), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(project, "appsettings.json")), Does.Not.Contain("Licenses"));
    }

    [Test]
    public async Task Cloud_NoProjectIdVariable_LeavesCsprojAndSuggestsConfigurationConnect()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(json["userSecretsId"], Is.Null);
        Assert.That(json["csprojUpdated"]!.GetValue<bool>(), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.EqualTo(ProjectFile));
        Assert.That(Directory.Exists(Path.Combine(_directory, ".appdata")), Is.False);

        UseSubdirectory("other");
        CliResult text = await RunAsync("new", "--name", "Other", "--cloud", "--no-build");
        Assert.That(text.Stdout, Does.Contain("1. Set the project's UserSecretsId, save its CI/CD API key"));
        Assert.That(text.Stdout, Does.Contain("umbraco cloud configuration connect").And.Contain("3. Publish, upload and deploy the site"));
        Assert.That(text.Stdout, Does.Contain("Do this before you run the site locally: without the configuration, the site runs but you can't log in to the backoffice."));
    }

    [Test]
    public async Task Cloud_ProjectIdVariable_SetsUserSecretsId()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-0000000000AB";

        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        const string fixedId = "umbraco-cloud-00000000-0000-0000-0000-0000000000ab";
        string project = Path.Combine(_directory, "src", "MySite", "MySite.csproj");
        Assert.That(CsprojUserSecretsId.Read(project), Is.EqualTo(fixedId));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["userSecretsId"]!.GetValue<string>(), Is.EqualTo(fixedId));
        Assert.That(json["csprojUpdated"]!.GetValue<bool>(), Is.True);
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"), "without the CI/CD API key nothing is pulled");
        Assert.That(Directory.Exists(_environment.DataDirectory), Is.False, "credentials are never saved");

        // Only the key is missing: the next step is to pull, not to set the UserSecretsId
        UseSubdirectory("other");
        CliResult text = await RunAsync("new", "--name", "Other", "--cloud", "--no-build");
        Assert.That(text.ExitCode, Is.EqualTo(ExitCodes.Success), text.ToString());
        Assert.That(text.Stdout, Does.Not.Contain("Set the project's UserSecretsId"));
        Assert.That(text.Stdout, Does.Contain("1. Save the project's CI/CD API key").And.Contain("umbraco cloud configuration connect --project \"src"));
        Assert.That(text.Stdout, Does.Not.Contain("umbraco cloud configuration pull"), "without a saved key, pull fails");
    }

    [Test]
    public async Task Cloud_InvalidProjectIdVariable_WarnsAndLeavesCsproj()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "project-1";
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";

        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("warning").And.Contain(CloudCredentialsResolver.ProjectIdVariable));
        Assert.That(JsonNode.Parse(result.Stdout)!["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(File.ReadAllText(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.EqualTo(ProjectFile));
    }

    [Test]
    public async Task Cloud_DoesNotWriteEnvUmbracoToGitignore()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_directory, ".gitignore")), Does.Not.Contain(".env"));
    }

    [Test]
    public async Task Configuration_Configured_PullsThemIntoTheUserSecrets()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.Is<CloudCredentials>(credentials => credentials.ProjectId == ProjectId && credentials.ApiKey == "key-1"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectConfiguration("development", new Dictionary<string, string> { ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t", ["Umbraco__CMS__Global__Id"] = "s3cr3t-id" }));

        CliResult result = await RunAsync("new", "--name", "MySite", "--deployment-type", "git", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("pulled"));
        Assert.That(json["configurationEnvironment"]!.GetValue<string>(), Is.EqualTo("development"));
        Assert.That(UserSecretsFile.Load(SecretsPath(FixedId)).Flatten(), Is.EquivalentTo(new Dictionary<string, string>
        {
            ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t",
            ["Umbraco:CMS:Global:Id"] = "s3cr3t-id",
        }));
        Assert.That(new CloudCredentialsStore(_environment.DataDirectory).Read(ProjectId)!.ApiKey, Is.Null, "the key is never saved");
        Assert.That(result.ToString(), Does.Not.Contain("s3cr3t").And.Not.Contain("key-1"));
    }

    [Test]
    public async Task Configuration_Configured_TextNamesTheEnvironmentAndTheCsproj()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.IsAny<CloudCredentials>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectConfiguration("development", new Dictionary<string, string> { ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t" }));

        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain($"Pulled the configuration from the development environment into the user secrets ({FixedId})."));
        Assert.That(result.Stdout, Does.Contain($"  Set UserSecretsId in {Path.Combine("src", "MySite", "MySite.csproj")}. Commit it"));
        Assert.That(result.Stdout, Does.Not.Contain("umbraco cloud configuration connect").And.Not.Contain("before you run the site locally"));
    }

    [Test]
    public async Task Cloud_PullFails_OnlyWarns()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.IsAny<CloudCredentials>(), null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CloudApiException(System.Net.HttpStatusCode.NotFound, "Not available."));

        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        // A key from UMBRACO_CLOUD_API_KEY isn't saved, so the retry is connect, like the next step
        Assert.That(result.Stderr, Does.Contain("Couldn't pull the configuration")
            .And.Contain($"Run 'umbraco cloud configuration connect --project \"{Path.Combine("src", "MySite", "MySite.csproj")}\"' to try again.")
            .And.Not.Contain("umbraco cloud configuration pull"));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("failed"));
        Assert.That(json["userSecretsId"]!.GetValue<string>(), Is.EqualTo(FixedId), "the UserSecretsId is set even when the pull fails");
        Assert.That(File.Exists(SecretsPath(FixedId)), Is.False);

        UseSubdirectory("other");
        CliResult text = await RunAsync("new", "--name", "Other", "--cloud", "--no-build");
        Assert.That(text.Stdout, Does.Contain("1. Pull the configuration from Umbraco Cloud").And.Contain("umbraco cloud configuration connect --project \"src"));
        Assert.That(text.Stdout, Does.Not.Contain("umbraco cloud configuration pull"), "a key from the environment variable isn't saved, so pull fails");
    }

    [Test]
    public async Task Interactive_NuGetUnreachable_AsksToTryAgainAndKeepsTheAnswers()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _nuGet.FailNext("Umbraco.Templates");
        _prompter.Setup(x => x.AskAsync(It.Is<string>(question => question.Contains("Name of the new Umbraco project")), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("MySite");
        _prompter.Setup(x => x.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        CliResult result = await RunAsync("new", "--version", "18", "--cloud", "false", "--add", "none", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Could not reach nuget.org: No such host is known.").And.Contain("Check your internet connection."));
        Assert.That(JsonNode.Parse(result.Stdout)!["projectPath"]!.GetValue<string>(), Does.EndWith("MySite.csproj"));
        _prompter.Verify(x => x.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>()), Times.Once);

        // The answers given before the failure aren't asked again
        _prompter.Verify(x => x.AskAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _prompter.Verify(x => x.SelectAsync(DirectoryQuestion, It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Interactive_NuGetUnreachable_NotTriedAgain_FailsWithTheNetworkErrorAndWritesNothing()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _nuGet.FailNext("Umbraco.Templates");
        _prompter.Setup(x => x.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "false", "--add", "none", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Could not reach nuget.org: No such host is known."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task NuGetUnreachable_WithoutPrompts_FailsWithTheNetworkErrorWithoutAsking()
    {
        _nuGet.FailNext("Umbraco.Templates");

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Could not reach nuget.org: No such host is known."));
        Assert.That(_prompter.Invocations, Is.Empty);
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task Interactive_NuGetUnreachableForAProductPackage_AsksToTryAgainAfterTheProducts()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _nuGet.FailNext("Umbraco.Forms");
        _prompter.Setup(x => x.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        CliResult result = await RunAsync("new", "--name", "MySite", "--version", "18", "--cloud", "false", "--add", "forms", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(PackageIds(JsonNode.Parse(result.Stdout)!), Does.Contain("Umbraco.Forms"));
        _prompter.Verify(x => x.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Interactive_Cloud_CheckUnreachable_AsksToTryAgainWithTheSameIdAndKey()
    {
        MockSequence sequence = SetUpInteractiveSequenceUntilTheProjectId();
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("key-1");
        _prompter.InSequence(sequence).Setup(x => x.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SetUpProductsLast(sequence);
        SetUpUnreachableCheckThenAccepted("key-1");
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.Is<CloudCredentials>(credentials => credentials.ProjectId == ProjectId && credentials.ApiKey == "key-1"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectConfiguration("development", new Dictionary<string, string> { ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t" }));

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["configuration"]!.GetValue<string>(), Is.EqualTo("pulled"));
        Assert.That(result.Stderr, Does.Contain("No such host is known.").And.Contain("Check your internet connection."));
        _prompter.Verify(x => x.AskOptionalSecretAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        _cloudApi.Verify(x => x.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()), Times.Exactly(2));
        Assert.That(result.ToString(), Does.Not.Contain("key-1").And.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task Interactive_Cloud_CheckUnreachable_NotTriedAgain_CreatesTheProjectWithoutConnecting()
    {
        MockSequence sequence = SetUpInteractiveSequenceUntilTheProjectId();
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("key-1");
        _prompter.InSequence(sequence).Setup(x => x.ConfirmAsync(NetworkRetry.Question, true, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        SetUpProductsLast(sequence);
        SetUpUnreachableCheckThenAccepted("key-1");

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(result.Stderr, Does.Contain("umbraco cloud configuration connect"));
        _cloudApi.Verify(x => x.GetLatestDeploymentIdAsync(It.IsAny<CloudCredentials>(), null, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    private void SetUpUnreachableCheckThenAccepted(string key)
    {
        var unreachable = new HttpRequestException("No such host is known.");
        _cloudApi
            .SetupSequence(x => x.GetLatestDeploymentIdAsync(It.Is<CloudCredentials>(credentials => credentials.ApiKey == key), null, false, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CliException($"Umbraco Cloud failed getting the latest deployment ({unreachable.Message}).", ExitCodes.Error, innerException: unreachable))
            .ReturnsAsync("deployment-1");
    }

    private void SetUpEmptyProjectId()
        => _prompter.Setup(x => x.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(string.Empty);

    private MockSequence SetUpInteractiveSequenceUntilTheProjectId()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        var sequence = new MockSequence();
        _prompter
            .InSequence(sequence)
            .Setup(x => x.SelectAsync("Which Umbraco version?", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> choices, CancellationToken _) => choices[0]);
        _prompter
            .InSequence(sequence)
            .Setup(x => x.ConfirmAsync("Will it be hosted on Umbraco Cloud?", true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return sequence;
    }

    private void SetUpProductsLast(MockSequence sequence)
        => _prompter
            .InSequence(sequence)
            .Setup(x => x.SelectManyAsync("Which Umbraco Products should be added?", It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

    private void SetUpCheck(string key, bool accepted)
    {
        var setup = _cloudApi.Setup(x => x.GetLatestDeploymentIdAsync(It.Is<CloudCredentials>(credentials => credentials.ApiKey == key), null, false, It.IsAny<CancellationToken>()));
        if (accepted)
        {
            setup.ReturnsAsync("deployment-1");
        }
        else
        {
            setup.ThrowsAsync(new CloudApiException(System.Net.HttpStatusCode.Unauthorized, "Rejected."));
        }
    }

    [Test]
    public async Task Interactive_Cloud_AsksIdAndKeyBeforeProducts_SavesKeyAndPulls()
    {
        MockSequence sequence = SetUpInteractiveSequenceUntilTheProjectId();
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("key-1");
        SetUpProductsLast(sequence);
        SetUpCheck("key-1", accepted: true);
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.Is<CloudCredentials>(credentials => credentials.ProjectId == ProjectId && credentials.ApiKey == "key-1"), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectConfiguration("development", new Dictionary<string, string> { ["UMBRACO_DEPLOY_API_SECRET"] = "s3cr3t" }));

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        var store = new CloudCredentialsStore(_environment.DataDirectory);
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("pulled"));
        Assert.That(json["userSecretsId"]!.GetValue<string>(), Is.EqualTo(FixedId));
        Assert.That(json["credentialsFile"]!.GetValue<string>(), Is.EqualTo(store.PathFor(ProjectId)));
        Assert.That(store.Read(ProjectId)!.ApiKey, Is.EqualTo("key-1"));
        Assert.That(result.ToString(), Does.Not.Contain("key-1").And.Not.Contain("s3cr3t"));
    }

    [Test]
    public async Task Interactive_Cloud_EmptyProjectId_NoUserSecretsIdAndConfigurationConnectStep()
    {
        MockSequence sequence = SetUpInteractiveSequenceUntilTheProjectId();
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(string.Empty);
        SetUpProductsLast(sequence);

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("umbraco cloud configuration connect"));
        Assert.That(CsprojUserSecretsId.Read(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.Null);
        Assert.That(_cloudApi.Invocations, Is.Empty);
    }

    [Test]
    public async Task Interactive_Cloud_EmptyKey_IsNotConnectedAndWritesNothingToTheProject()
    {
        MockSequence sequence = SetUpInteractiveSequenceUntilTheProjectId();
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(string.Empty);
        SetUpProductsLast(sequence);

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(json["userSecretsId"], Is.Null);
        Assert.That(File.ReadAllText(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.EqualTo(ProjectFile));
        Assert.That(_cloudApi.Invocations, Is.Empty);
    }

    [Test]
    public async Task Interactive_Cloud_RejectedThreeTimes_StillCreatesTheProjectWithoutUserSecretsId()
    {
        MockSequence sequence = SetUpInteractiveSequenceUntilTheProjectId();
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("bad-1");
        _prompter.InSequence(sequence).Setup(x => x.AskAsync(CloudConnector.ProjectIdRetryQuestion, ProjectId, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("bad-2");
        _prompter.InSequence(sequence).Setup(x => x.AskAsync(CloudConnector.ProjectIdRetryQuestion, ProjectId, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("bad-3");
        SetUpProductsLast(sequence);
        SetUpCheck("bad-1", accepted: false);
        SetUpCheck("bad-2", accepted: false);
        SetUpCheck("bad-3", accepted: false);

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("wasn't accepted"));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["userSecretsId"], Is.Null);
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(json["credentialsFile"], Is.Null);
        Assert.That(File.ReadAllText(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.EqualTo(ProjectFile));
        Assert.That(result.ToString(), Does.Not.Contain("bad-"));
    }

    [Test]
    public async Task Interactive_Cloud_ProjectIdVariableAndRejectedKey_DoesNotSetUserSecretsId()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        MockSequence sequence = SetUpInteractiveSequenceUntilTheProjectId();
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("bad-1");
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("bad-2");
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ReturnsAsync("bad-3");
        SetUpProductsLast(sequence);
        SetUpCheck("bad-1", accepted: false);
        SetUpCheck("bad-2", accepted: false);
        SetUpCheck("bad-3", accepted: false);

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["userSecretsId"], Is.Null);
        Assert.That(File.ReadAllText(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.EqualTo(ProjectFile));
    }

    [Test]
    public async Task Interactive_CancelledAtTheKeyQuestion_WritesNothing()
    {
        MockSequence sequence = SetUpInteractiveSequenceUntilTheProjectId();
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalSecretAsync(CloudConnector.ApiKeyOptionalQuestion, It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress");

        Assert.That(result.ExitCode, Is.Not.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(Directory.Exists(Path.Combine(_directory, "src")), Is.False);
        Assert.That(_commands, Is.Empty);
        Assert.That(File.Exists(new CloudCredentialsStore(_environment.DataDirectory).PathFor(ProjectId)), Is.False);
    }

    [Test]
    public async Task Interactive_Cloud_UnreadableCredentialsFile_IsNotConnectedAndLeavesTheCsprojUnchanged()
    {
        string file = new CloudCredentialsStore(_environment.DataDirectory).PathFor(ProjectId);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "not json");
        MockSequence sequence = SetUpInteractiveSequenceUntilTheProjectId();
        _prompter.InSequence(sequence).Setup(x => x.AskOptionalAsync(CloudConnector.ProjectIdQuestion, It.IsAny<CancellationToken>())).ReturnsAsync(ProjectId);
        SetUpProductsLast(sequence);

        CliResult result = await RunAsync("new", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("warning").And.Contain("can't be read"));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["userSecretsId"], Is.Null);
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(json["credentialsFile"], Is.Null);
        Assert.That(File.ReadAllText(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.EqualTo(ProjectFile));
        Assert.That(_cloudApi.Invocations, Is.Empty);
    }

    [Test]
    public async Task ProjectIdOption_ImpliesCloud()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--project-id", ProjectId, "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["cloud"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task ProjectIdOption_WithCloudFalse_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--cloud", "false", "--project-id", ProjectId, "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("--project-id can only be used for an Umbraco Cloud project."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task ProjectIdOption_Invalid_ReturnsUsageExitCodeAndWritesNothing()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--project-id", "nope", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("isn't an Umbraco Cloud project ID"));
        Assert.That(_commands, Is.Empty);
        Assert.That(Directory.GetFileSystemEntries(_directory), Is.Empty);
    }

    [Test]
    public async Task NonInteractive_ProjectIdOptionWithoutKey_SetsUserSecretsIdWithoutARequest()
    {
        CliResult result = await RunAsync("new", "--name", "MySite", "--project-id", ProjectId.ToUpperInvariant(), "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_cloudApi.Invocations, Is.Empty);
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(json["userSecretsId"]!.GetValue<string>(), Is.EqualTo(FixedId));
        Assert.That(json["credentialsFile"], Is.Null);
    }

    private static NewResult PulledResult() => new()
    {
        Created = true,
        Cloud = true,
        DeploymentType = "artifact",
        RepositoryRoot = "/repo",
        ProjectPath = "/repo/src/MySite/MySite.csproj",
        CmsVersion = "18.2.0",
        ReleaseType = "STS",
        LifecyclePhase = "active",
        Packages = [],
        FilesWritten = [],
        Built = true,
        Configuration = "pulled",
        UserSecretsId = FixedId,
        CsprojUpdated = false,
        CopiedValues = 0,
    };

    private static IEnumerable<string> PackageIds(JsonNode json) => json["packages"]!.AsArray().Select(package => package!["id"]!.GetValue<string>());

    private void UseSubdirectory(string name)
    {
        string directory = Path.Combine(_directory, name);
        Directory.CreateDirectory(directory);
        _environment.CurrentDirectory = directory;
    }
}
