using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Init;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.New;
using Umbraco.Cli.Infrastructure.UserSecrets;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud.Init;

[TestFixture]
internal class CloudInitCommandTests : CloudProjectCommandTestBase
{
    private const string ProjectId = "00000000-0000-0000-0000-000000000001";

    private const string FixedId = "umbraco-cloud-" + ProjectId;

    [Test]
    public async Task New_CreatesTheCloudScaffoldAndAddsPackages()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--deployment-type", "git", "--add", "forms", "-o", "json", "--", "--development-database-type", "SQLite");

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
        Assert.That(_commands.Single(command => command[0] == "new" && command[1] == "install")[2], Is.EqualTo("Umbraco.Templates@18.2.0"));
        Assert.That(_commands.Select(command => command[0]), Does.Contain("restore").And.Contain("build"));
    }

    [TestCase("backoffice", "BackofficeDevelopment")]
    [TestCase("ide", "IDEDevelopment")]
    public async Task New_DevelopmentMode_IsPassedToTheTemplate(string mode, string expected)
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--development-mode", mode, "--no-build");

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
        CliResult result = await RunAsync(["cloud", "init", "--name", "MySite", "--no-build", "--", .. templateOptions]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject[..^templateOptions.Length], Does.Not.Contain("--development-mode"));
        Assert.That(newProject[^templateOptions.Length..], Is.EqualTo(templateOptions));
    }

    [Test]
    public async Task New_TextOutput_RecommendsDeployInitAndARunBeforePublishing()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("umbraco deploy init --project").And.Contain("Run the project locally first").And.Contain("dotnet publish"));
    }

    [Test]
    public void Text_ListsTheProductsNextStepsWithTheProjectPath()
    {
        ProductCatalog.Product deploy = ProductCatalog.LoadEmbedded().FindProduct("deploy")!;

        string text = CloudInitText.Format(PulledResult(), [deploy], _directory, previousUserSecretsId: null);

        Assert.That(text, Does.Contain(string.Join(Environment.NewLine,
            "  1. Optionally configure the environments to transfer content between with Umbraco Deploy (Umbraco Cloud provisions the ApiSecret):",
            "       umbraco deploy init --project \"/repo/src/MySite/MySite.csproj\"",
            "  2. Run the project locally first, so Umbraco installs and Umbraco Deploy writes the schema to umbraco/Deploy/Revision:",
            "       dotnet run --project \"/repo/src/MySite/MySite.csproj\"",
            "  3. Deploy the published output")));
    }

    [Test]
    public void Text_WithoutProductNextSteps_SuggestsARun()
    {
        ProductCatalog.Product forms = ProductCatalog.LoadEmbedded().FindProduct("forms")!;

        string text = CloudInitText.Format(PulledResult(), [forms], _directory, previousUserSecretsId: null);

        Assert.That(text, Does.Contain(string.Join(Environment.NewLine,
            "  1. Run the project locally, so Umbraco installs:",
            "       dotnet run --project \"/repo/src/MySite/MySite.csproj\"",
            "  2. Deploy the published output")));
        Assert.That(text, Does.Not.Contain("umbraco deploy init"));
    }

    [Test]
    public async Task New_ArtifactDeployment_IsTheDefaultAndHasNoDotUmbracoOrReadme()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["deploymentType"]!.GetValue<string>(), Is.EqualTo("artifact"));
        Assert.That(File.Exists(Path.Combine(_directory, ".umbraco")), Is.False);
        Assert.That(File.Exists(Path.Combine(_directory, "README.md")), Is.False);
        Assert.That(File.Exists(Path.Combine(_directory, "NuGet.config")), Is.False);
        string solution = File.ReadAllText(Path.Combine(_directory, "MySite.slnx"));
        Assert.That(solution, Does.Not.Contain(".umbraco").And.Not.Contain("README.md"));
    }

    [Test]
    public async Task New_TextOutput_ShowsTheNextStepsForTheDeploymentType()
    {
        UseSubdirectory("a");
        CliResult artifact = await RunAsync("cloud", "init", "--name", "MySite", "--no-build");
        UseSubdirectory("g");
        CliResult git = await RunAsync("cloud", "init", "--name", "MySite", "--deployment-type", "git", "--no-build");

        Assert.That(artifact.Stdout, Does.Contain("dotnet publish").And.Not.Contain("Git deployment"));
        Assert.That(git.Stdout, Does.Contain("Git deployment").And.Not.Contain("dotnet publish"));
    }

    [Test]
    public async Task New_ExcludeGitignore_CreatesNoGitignoreFiles()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--exclude-gitignore", "--no-build");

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

        CliResult conflict = await RunAsync("cloud", "init", "--name", "MySite", "--no-build");
        CliResult excluded = await RunAsync("cloud", "init", "--name", "MySite", "--exclude-gitignore", "--no-build");

        Assert.That(conflict.ExitCode, Is.EqualTo(ExitCodes.Usage), conflict.ToString());
        Assert.That(conflict.Stderr, Does.Contain(".gitignore"));
        Assert.That(excluded.ExitCode, Is.EqualTo(ExitCodes.Success), excluded.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_directory, ".gitignore")), Is.EqualTo("mine"));
    }

    [Test]
    public async Task New_ReusesTheCachedTemplate()
    {
        UseSubdirectory("a");
        await RunAsync("cloud", "init", "--name", "First", "--no-build");
        UseSubdirectory("b");
        await RunAsync("cloud", "init", "--name", "Second", "--no-build");

        Assert.That(_commands.Count(command => command[0] == "new" && command[1] == "install"), Is.EqualTo(1));
    }

    [Test]
    public async Task New_Lts_UsesTheNewestLtsVersion()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--version", "lts", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!["cmsVersion"]!.GetValue<string>(), Is.EqualTo("17.7.0"));
    }

    [Test]
    public async Task New_EndOfLife_IsRefusedUnlessAllowed()
    {
        _nuGet.Add("Umbraco.Cms", "17.0.1").Add("Umbraco.Templates", "17.8.0");
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2029, 1, 1, 0, 0, 0, TimeSpan.Zero));

        UseSubdirectory("a");
        CliResult refused = await RunAsync(timeProvider, "cloud", "init", "--name", "Old", "--version", "17");
        UseSubdirectory("b");
        CliResult allowed = await RunAsync(timeProvider, "cloud", "init", "--name", "Old", "--version", "17", "--allow-end-of-life", "--no-build");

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

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("already contains").And.Contain("Directory.Packages.props").And.Contain("MySite").And.Contain("Run umbraco cloud init in a directory without these files."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task New_DirectoryWithOtherFiles_IsAllowed()
    {
        File.WriteAllText(Path.Combine(_directory, "setup.ps1"), "x");
        Directory.CreateDirectory(Path.Combine(_directory, "nupkg"));

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.ReadAllText(Path.Combine(_directory, "setup.ps1")), Is.EqualTo("x"));
    }

    [Test]
    public async Task New_Interactive_PromptsForTheVersionAndProducts()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        _prompter
            .Setup(x => x.SelectAsync("Which Umbraco version?", It.Is<IReadOnlyList<string>>(choices => choices.Count == 2 && choices[0].StartsWith("Umbraco 18.2.0 (STS")), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, IReadOnlyList<string> choices, CancellationToken _) => choices[1]);
        _prompter
            .Setup(x => x.SelectManyAsync(It.IsAny<string>(), It.Is<IReadOnlyList<string>>(choices => choices.SequenceEqual(new[] { "Umbraco Forms (forms)" })), It.IsAny<CancellationToken>()))
            .ReturnsAsync(["Umbraco Forms (forms)"]);

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "--no-progress", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["cmsVersion"]!.GetValue<string>(), Is.EqualTo("17.7.0"));
        Assert.That(json["packages"]!.AsArray().Select(package => package!["id"]!.GetValue<string>()), Does.Contain("Umbraco.Forms"));
    }

    [Test]
    public async Task UnknownProduct_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--add", "commerce");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Use --add with one of: forms"));
    }

    [Test]
    public async Task NoNameAndNotInteractive_ReturnsUsageExitCodeSuggestingName()
    {
        CliResult result = await RunAsync("cloud", "init");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("The new Umbraco project needs a name."));
        Assert.That(result.Stderr, Does.Contain("Use --name to name the new Umbraco project."));
        Assert.That(result.Stderr, Does.Not.Contain("No project file"));
    }

    [Test]
    public async Task New_DirectoryWithAProjectFile_ReturnsUsageExitCodeSuggestingPrepare()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("umbraco cloud prepare"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task New_DirectoryWithAnotherProjectFile_DoesNotCallItAnUmbracoProject()
    {
        // init doesn't check the project's references, so a class library is refused without being called an Umbraco project
        File.WriteAllText(Path.Combine(_directory, "Library.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("already contains a project (Library.csproj)."));
        Assert.That(result.Stderr, Does.Contain("If it's an Umbraco project, use umbraco cloud prepare"));
        Assert.That(result.Stderr, Does.Not.Contain("already contains an Umbraco project"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task New_DirectoryWithAProjectFile_Interactive_FailsBeforeAnyPrompt()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("cloud", "init");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("umbraco cloud prepare"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task New_OutputOption_IsTheOutputFormat()
    {
        CliResult invalid = await RunAsync("cloud", "init", "--name", "MySite", "--output", "a");
        CliResult json = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "-o", "json");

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
    public async Task TokensBeforeDoubleDash_AreRefusedWithoutEchoingValues(params string[] tokens)
    {
        CliResult result = await RunAsync(["cloud", "init", "--name", "MySite", "--no-build", .. tokens]);
        CliResult json = await RunAsync(["cloud", "init", "--name", "MySite", "--no-build", "-o", "json", .. tokens]);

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
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "--my-secret", "hunter2", "--", "--development-database-type", "SQLite");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown option --my-secret."));
        Assert.That(result.ToString(), Does.Not.Contain("hunter2").IgnoreCase);
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task Typo_IsNamed()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--nme", "typo");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown option --nme. Options for 'dotnet new umbraco' go after --, e.g. umbraco cloud init --name MySite -- --development-database-type SQLite."));
        Assert.That(result.Stderr, Does.Not.Contain("typo"));
        Assert.That(result.Stderr, Does.Not.Contain("umbraco cloud prepare"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task SeveralUnknownOptions_AreNamedTogether()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--a", "x", "--b", "y");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown options --a, --b. Options for 'dotnet new umbraco' go after --"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task RepeatedUnknownOption_IsNamedOnce()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--a", "x", "--a", "y");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown option --a. Options for 'dotnet new umbraco' go after --"));
        Assert.That(result.Stderr, Does.Not.Contain("--a, --a"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task ProjectOption_PointsToPrepareWithoutEchoingThePath()
    {
        CreateExistingProject(Path.Combine("src", "Site"), ("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("cloud", "init", "--project", "src/Site");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown option --project."));
        Assert.That(result.Stderr, Does.Contain("To prepare an existing Umbraco project, use umbraco cloud prepare --project <path>."));
        Assert.That(result.Stderr, Does.Not.Contain("src/Site").And.Not.Contain(Path.Combine("src", "Site")));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task ProjectOption_InADirectoryWithAProjectFile_PointsToPrepare()
    {
        CreateExistingProject(("Umbraco.Cms", "17.7.0"));

        CliResult result = await RunAsync("cloud", "init", "--project=Site.csproj");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("umbraco cloud prepare --project"));
        Assert.That(result.Stderr, Does.Not.Contain("Site.csproj"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task NoSafeName_SaysThereAreUnknownOptions()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "-pHunter2");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown options before --. Options for 'dotnet new umbraco' go after --, e.g. umbraco cloud init --name MySite -- --development-database-type SQLite."));
    }

    [TestCase("-o", "elsewhere")]
    [TestCase("--output", "elsewhere")]
    [TestCase("-n", "Other")]
    [TestCase("--name=Other")]
    public async Task ReservedTemplateOptions_AreRefused(params string[] tokens)
    {
        CliResult result = await RunAsync(["cloud", "init", "--name", "MySite", "--no-build", "--", .. tokens]);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"{tokens[0].Split('=')[0]} can't be passed to 'dotnet new umbraco'."));
        Assert.That(result.Stderr, Does.Contain("Use --name for the project name, and run umbraco cloud init in the directory to create it in."));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task NameWithEquals_IsTheName()
    {
        CliResult result = await RunAsync("cloud", "init", "--name=MySite", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(File.Exists(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.True);
    }

    [Test]
    public async Task SecondDoubleDash_IsForwarded()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "--", "--a", "--", "--b");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] newProject = _commands.Single(command => command[0] == "new" && command[1] == "umbraco");
        Assert.That(newProject[^3..], Is.EqualTo(new[] { "--a", "--", "--b" }));
    }

    [Test]
    public async Task ResponseFileAfterDoubleDash_IsForwardedAsIs()
    {
        string responseFile = Path.Combine(_directory, "file");
        File.WriteAllText(responseFile, "--development-database-type SQLite");

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "--", $"@{responseFile}");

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

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", $"@{responseFile}");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unknown options before --."));
        Assert.That(result.ToString(), Does.Not.Contain("from-the-file"));
        Assert.That(_commands, Is.Empty);
    }

    [Test]
    public async Task Help_ShowsOnlyInitOptions()
    {
        CliResult result = await RunAsync("cloud", "init", "--help");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("--name").And.Contain("--version").And.Contain("--development-mode").And.Contain("--exclude-gitignore").And.Contain("--allow-end-of-life"));
        Assert.That(result.Stdout, Does.Not.Contain("--project"));
        Assert.That(result.Stdout, Does.Contain("The format of the command result").And.Not.Contain("The repository root"));
    }

    [Test]
    public async Task Help_HasNoIdentityOptions()
    {
        CliResult result = await RunAsync("cloud", "init", "--help");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Not.Contain("--identity-client"));
    }

    [Test]
    public async Task New_WritesNoUmbracoCloudJsonOrLicences()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--add", "forms", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string project = Path.Combine(_directory, "src", "MySite");
        Assert.That(File.Exists(Path.Combine(project, "umbraco-cloud.json")), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(project, "appsettings.json")), Does.Not.Contain("Licenses"));
    }

    [Test]
    public async Task CloudInit_NoProjectIdVariable_LeavesCsprojAndSuggestsConfigurationInit()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(json["userSecretsId"], Is.Null);
        Assert.That(json["csprojUpdated"]!.GetValue<bool>(), Is.False);
        Assert.That(File.ReadAllText(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.EqualTo(ProjectFile));
        Assert.That(Directory.Exists(Path.Combine(_directory, ".appdata")), Is.False);

        UseSubdirectory("other");
        CliResult text = await RunAsync("cloud", "init", "--name", "Other", "--no-build");
        Assert.That(text.Stdout, Does.Contain("1. Set the project's UserSecretsId, save its CI/CD API key"));
        Assert.That(text.Stdout, Does.Contain("umbraco cloud configuration init").And.Contain("4. Deploy"));
    }

    [Test]
    public async Task CloudInit_ProjectIdVariable_SetsUserSecretsId()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-0000000000AB";

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "-o", "json");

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
        CliResult text = await RunAsync("cloud", "init", "--name", "Other", "--no-build");
        Assert.That(text.ExitCode, Is.EqualTo(ExitCodes.Success), text.ToString());
        Assert.That(text.Stdout, Does.Not.Contain("Set the project's UserSecretsId"));
        Assert.That(text.Stdout, Does.Contain(CloudCredentialsResolver.ApiKeyVariable).And.Contain("umbraco cloud configuration pull").And.Contain("umbraco cloud configuration init"));
    }

    [Test]
    public async Task CloudInit_InvalidProjectIdVariable_WarnsAndLeavesCsproj()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "project-1";
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("warning").And.Contain(CloudCredentialsResolver.ProjectIdVariable));
        Assert.That(JsonNode.Parse(result.Stdout)!["configuration"]!.GetValue<string>(), Is.EqualTo("not-configured"));
        Assert.That(File.ReadAllText(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.EqualTo(ProjectFile));
    }

    [Test]
    public async Task CloudInit_DoesNotWriteEnvUmbracoToGitignore()
    {
        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build");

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

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--deployment-type", "git", "--no-build", "-o", "json");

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

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain($"Pulled the configuration from the development environment into the user secrets ({FixedId})."));
        Assert.That(result.Stdout, Does.Contain($"  Set UserSecretsId in {Path.Combine("src", "MySite", "MySite.csproj")}. Commit it"));
        Assert.That(result.Stdout, Does.Not.Contain("umbraco cloud configuration init"));
    }

    [Test]
    public async Task CloudInit_PullFails_OnlyWarns()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = ProjectId;
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _cloudApi
            .Setup(x => x.GetConfigurationAsync(It.IsAny<CloudCredentials>(), null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CloudApiException(System.Net.HttpStatusCode.NotFound, "Not available."));

        CliResult result = await RunAsync("cloud", "init", "--name", "MySite", "--no-build", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Couldn't pull the configuration").And.Contain("umbraco cloud configuration pull"));
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["configuration"]!.GetValue<string>(), Is.EqualTo("failed"));
        Assert.That(json["userSecretsId"]!.GetValue<string>(), Is.EqualTo(FixedId), "the UserSecretsId is set even when the pull fails");
        Assert.That(File.Exists(SecretsPath(FixedId)), Is.False);

        UseSubdirectory("other");
        CliResult text = await RunAsync("cloud", "init", "--name", "Other", "--no-build");
        Assert.That(text.Stdout, Does.Contain("1. Pull the configuration from Umbraco Cloud"));
    }

    private static CloudInitResult PulledResult() => new()
    {
        Created = true,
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

    private void UseSubdirectory(string name)
    {
        string directory = Path.Combine(_directory, name);
        Directory.CreateDirectory(directory);
        _environment.CurrentDirectory = directory;
    }
}
