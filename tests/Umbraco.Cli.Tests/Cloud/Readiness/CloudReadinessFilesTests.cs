using System.Text.Json.Nodes;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Readiness;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud.Readiness;

[TestFixture]
public class CloudReadinessFilesTests
{
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_directory, recursive: true);

    [Test]
    public void CloudScaffold_WritesRootAndProjectFiles()
    {
        string project = Directory.CreateDirectory(Path.Combine(_directory, "src", "MySite")).FullName;

        IReadOnlyList<string> written = CloudScaffold.Write(_directory, project, "MySite", 17, gitDeployment: true);

        Assert.That(written.Select(path => Path.GetRelativePath(_directory, path).Replace('\\', '/')), Is.EquivalentTo(new[]
        {
            "README.md", "src/MySite/appsettings.Staging.json", "src/MySite/appsettings.Production.json",
        }));
        Assert.That(File.ReadAllText(Path.Combine(_directory, "README.md")), Does.Contain("cd src/MySite").And.Contain("└── README.md").And.Not.Contain("UmbracoProject").And.Not.Contain("NuGet.config"));
        Assert.That(JsonNode.Parse(File.ReadAllText(Path.Combine(project, "appsettings.Production.json")))!["Umbraco"]!["CMS"]!["Hosting"]!["Debug"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public void CloudScaffold_ForArtifactDeployments_WritesNoReadme()
    {
        string project = Directory.CreateDirectory(Path.Combine(_directory, "src", "MySite")).FullName;

        IReadOnlyList<string> written = CloudScaffold.Write(_directory, project, "MySite", 17, gitDeployment: false);

        Assert.That(written.Select(Path.GetFileName), Does.Not.Contain("README.md"));
        Assert.That(CloudScaffold.GetRootFileNames(gitDeployment: false), Is.Empty);
    }

    [Test]
    public void DotUmbracoFile_Create_UsesForwardSlashes()
        => Assert.That(DotUmbracoFile.Create("src\\MySite", "MySite.csproj"), Is.EqualTo("[project]\nbase = \"src/MySite\"\ncsproj = \"MySite.csproj\"\n"));

    [Test]
    public void DotUmbracoFile_Ensure_WritesAtTheGitRoot()
    {
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        string project = CreateProject("src/Web/Web.csproj");

        string? written = DotUmbracoFile.Ensure(project, _ => Assert.Fail("No warning expected"));

        Assert.That(written, Is.EqualTo(Path.Combine(_directory, ".umbraco")));
        Assert.That(DotUmbracoFile.Resolve(written!), Is.EqualTo(project));
    }

    [Test]
    public void DotUmbracoFile_Ensure_WritesAtTheRootOfAWorktree()
    {
        File.WriteAllText(Path.Combine(_directory, ".git"), "gitdir: /elsewhere/.git/worktrees/site");
        string project = CreateProject("src/Web/Web.csproj");

        string? written = DotUmbracoFile.Ensure(project, _ => Assert.Fail("No warning expected"));

        Assert.That(written, Is.EqualTo(Path.Combine(_directory, ".umbraco")));
    }

    [Test]
    public void DotUmbracoFile_Ensure_ProjectAtTheGitRoot_UsesDotAsTheBase()
    {
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        string project = CreateProject("Web.csproj");

        string? written = DotUmbracoFile.Ensure(project, _ => Assert.Fail("No warning expected"));

        Assert.That(File.ReadAllText(written!), Is.EqualTo(DotUmbracoFile.Create(".", "Web.csproj")));
    }

    [Test]
    public void DotUmbracoFile_FindRoot_WithoutGitUsesTheSolutionDirectoryElseTheProject()
    {
        string project = CreateProject("src/Web/Web.csproj");
        Assert.That(DotUmbracoFile.FindRoot(Path.GetDirectoryName(project)!), Is.EqualTo(Path.GetDirectoryName(project)));

        File.WriteAllText(Path.Combine(_directory, "Site.slnx"), "<Solution />");
        Assert.That(DotUmbracoFile.FindRoot(Path.GetDirectoryName(project)!), Is.EqualTo(_directory));
    }

    [Test]
    public void DotUmbracoFile_Ensure_KeepsAnExistingFileAndWarnsWhenItPointsElsewhere()
    {
        string project = CreateProject("src/Web/Web.csproj");
        File.WriteAllText(Path.Combine(_directory, ".umbraco"), DotUmbracoFile.Create("src/Other", "Other.csproj"));
        var warnings = new List<string>();

        string? written = DotUmbracoFile.Ensure(project, warnings.Add);

        Assert.That(written, Is.Null);
        Assert.That(warnings.Single(), Does.Contain("Other.csproj"));
    }

    [Test]
    public void GitignoreHints_ListsMissingEntries()
    {
        Assert.That(GitignoreHints.GetMissing(_directory), Is.EqualTo(GitignoreHints.ExpectedEntries));

        File.WriteAllLines(Path.Combine(_directory, ".gitignore"), ["bin/", "**/wwwroot/media", " **/umbraco/Logs/ "]);
        Assert.That(GitignoreHints.GetMissing(_directory), Is.EqualTo(new[] { "**/umbraco/Data/TEMP/", "**/umbraco/Deploy/deploy*" }));
    }

    private string CreateProject(string relativePath)
    {
        string path = Path.Combine(_directory, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "<Project />");
        return path;
    }
}
