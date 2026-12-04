using NUnit.Framework;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.Cloud.Projects;

[TestFixture]
internal sealed class WebProjectLocatorTests
{
    private const string IdA = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string IdB = "8f2504e0-4f89-11d3-9a0c-0305e82c3302";

    private string _temp = null!;
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        // The repository, and a folder next to it that's outside it
        _temp = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        _root = Path.Combine(_temp, "repository");
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_temp, recursive: true);

    [Test]
    public void FindDotUmbraco_AtTheRepositoryRoot_IsFoundFromAProjectBelowIt()
    {
        string dotUmbraco = Path.Combine(_root, ".umbraco");
        File.WriteAllText(dotUmbraco, DotUmbracoText("src/Web", "Web.csproj"));
        string project = Directory.CreateDirectory(Path.Combine(_root, "src", "Web")).FullName;

        Assert.That(WebProjectLocator.FindDotUmbraco(project), Is.EqualTo(dotUmbraco));
    }

    [Test]
    public void FindDotUmbraco_AboveTheRepositoryRoot_IsNotFound()
    {
        File.WriteAllText(Path.Combine(_temp, ".umbraco"), DotUmbracoText("repository", "Web.csproj"));
        string project = Directory.CreateDirectory(Path.Combine(_root, "src", "Web")).FullName;

        Assert.That(WebProjectLocator.FindDotUmbraco(project), Is.Null);
    }

    [Test]
    public void FindDotUmbraco_OutsideARepository_OnlyChecksTheDirectory()
    {
        string outside = Directory.CreateDirectory(Path.Combine(_temp, "plain")).FullName;
        string project = Directory.CreateDirectory(Path.Combine(outside, "src")).FullName;
        File.WriteAllText(Path.Combine(outside, ".umbraco"), DotUmbracoText("src", "Web.csproj"));

        Assert.That(WebProjectLocator.FindDotUmbraco(project), Is.Null);
        Assert.That(WebProjectLocator.FindDotUmbraco(outside), Is.EqualTo(Path.Combine(outside, ".umbraco")));
    }

    [Test]
    public void FindProject_DotUmbraco_ReturnsItsCsproj()
    {
        string csproj = Csproj("src/Web/Web.csproj", null);
        File.WriteAllText(Path.Combine(_root, ".umbraco"), DotUmbracoText("src/Web", "Web.csproj"));
        string sub = Directory.CreateDirectory(Path.Combine(_root, "docs", "deep")).FullName;

        Assert.That(WebProjectLocator.FindProject(sub), Is.EqualTo(csproj));
    }

    [Test]
    public void FindProject_SingleCsprojInCurrentDirectory()
    {
        string csproj = Csproj("Web.csproj", null);

        Assert.That(WebProjectLocator.FindProject(_root), Is.EqualTo(csproj));
    }

    [Test]
    public void FindProject_SingleCsprojNextToOtherFiles_ReturnsIt()
    {
        string csproj = Csproj("Web.csproj", null);
        File.WriteAllText(Path.Combine(_root, "Program.cs"), "");

        Assert.That(WebProjectLocator.FindProject(_root), Is.EqualTo(csproj));
    }

    [Test]
    public void IsInside_TheBoundaryItselfOrItsParent_IsOutside()
    {
        Assert.That(WebProjectLocator.IsInside(_root, _root), Is.False);
        Assert.That(WebProjectLocator.IsInside(_temp, _root), Is.False);
        Assert.That(WebProjectLocator.IsInside(Path.Combine(_root, "Web.csproj"), _root), Is.True);
    }

    [Test]
    public void FindCloudProject_ProjectInTheCurrentDirectory_IsNearerThanOneBelowIt()
    {
        // Two project files in the current directory, so FindProject doesn't pick one, and one below it that sorts first
        string near = Csproj("Z1.csproj", $"umbraco-cloud-{IdA}");
        Csproj("Z2.csproj", $"umbraco-cloud-{IdA}");
        Csproj("A/Below.csproj", $"umbraco-cloud-{IdA}");

        Assert.That(WebProjectLocator.FindCloudProject(_root)!.CsprojPath, Is.EqualTo(near));
    }

    [Test]
    public void FindProject_SeveralCsprojsInCurrentDirectory_ReturnsNull()
    {
        Csproj("A.csproj", null);
        Csproj("B.csproj", null);

        Assert.That(WebProjectLocator.FindProject(_root), Is.Null);
    }

    [Test]
    public void FindProject_DotUmbracoBaseOutsideTheRepository_ThrowsUsageExceptionNamingThePath()
    {
        string outside = Csproj("../outside/Web.csproj", null);
        File.WriteAllText(Path.Combine(_root, ".umbraco"), DotUmbracoText("../outside", "Web.csproj"));

        UsageException exception = Assert.Throws<UsageException>(() => WebProjectLocator.FindProject(_root))!;

        Assert.That(exception.Message, Does.Contain(outside));
    }

    [Test]
    public void FindProject_DotUmbracoAbsoluteBase_ThrowsUsageExceptionNamingThePath()
    {
        string outside = Csproj("../outside/Web.csproj", null);
        File.WriteAllText(Path.Combine(_root, ".umbraco"), DotUmbracoText(Path.GetDirectoryName(outside)!.Replace('\\', '/'), "Web.csproj"));

        UsageException exception = Assert.Throws<UsageException>(() => WebProjectLocator.FindProject(_root))!;

        Assert.That(exception.Message, Does.Contain(outside));
    }

    [Test]
    public void FindProject_OutsideRepository_DotUmbracoAboveTheCurrentDirectory_ThrowsUsageException()
    {
        Directory.Delete(Path.Combine(_root, ".git"));
        Csproj("Web.csproj", null);
        string sub = Directory.CreateDirectory(Path.Combine(_root, "sub")).FullName;
        File.WriteAllText(Path.Combine(sub, ".umbraco"), DotUmbracoText("..", "Web.csproj"));

        Assert.Throws<UsageException>(() => WebProjectLocator.FindProject(sub));
    }

    [Test]
    public void FindProject_DotUmbracoInsideTheRepositoryThroughParentSegments_ReturnsIt()
    {
        string csproj = Csproj("src/Web/Web.csproj", null);
        string sub = Directory.CreateDirectory(Path.Combine(_root, "docs")).FullName;
        File.WriteAllText(Path.Combine(sub, ".umbraco"), DotUmbracoText("../src/Web", "Web.csproj"));

        Assert.That(WebProjectLocator.FindProject(sub), Is.EqualTo(csproj));
    }

    [Test]
    public void FindProject_CsprojIsASymbolicLinkOutsideTheRepository_ThrowsUsageExceptionNamingThePath()
    {
        string outside = Csproj("../outside/Web.csproj", null);
        string link = Path.Combine(_root, "Web.csproj");
        AssumeSymbolicLink(link, outside);

        UsageException exception = Assert.Throws<UsageException>(() => WebProjectLocator.FindProject(_root))!;

        Assert.That(exception.Message, Does.Contain(link));
    }

    [Test]
    public void FindCloudProject_CsprojBelowRootIsASymbolicLinkOutsideTheRepository_IsSkipped()
    {
        string outside = Csproj("../outside/Web.csproj", $"umbraco-cloud-{IdB}");
        AssumeSymbolicLink(Path.Combine(_root, "a", "Link.csproj"), outside);
        string web = Csproj("b/Web.csproj", $"umbraco-cloud-{IdA}");

        Assert.That(WebProjectLocator.FindCloudProject(_root)!.CsprojPath, Is.EqualTo(web));
    }

    [Test]
    public void FindProjectToSetUp_ProjectOfTheCurrentDirectory_WinsOverTheFixedId()
    {
        string own = Csproj("Web.csproj", null);
        Csproj("other/Other.csproj", $"umbraco-cloud-{IdA}");

        Assert.That(WebProjectLocator.FindProjectToSetUp(_root), Is.EqualTo(own));
    }

    [Test]
    public void FindProjectToSetUp_FixedIdBelowRoot_WinsOverOtherProjects()
    {
        Csproj("src/Core/Core.csproj", null);
        string web = Csproj("src/Web/Web.csproj", $"umbraco-cloud-{IdA}");

        Assert.That(WebProjectLocator.FindProjectToSetUp(_root), Is.EqualTo(web));
    }

    [Test]
    public void FindProjectToSetUp_SingleProjectBelowRoot_ReturnsItWhateverItsId()
    {
        string web = Csproj("src/Web/Web.csproj", "random");
        Csproj("src/Web/bin/Debug/Copy.csproj", null);

        Assert.That(WebProjectLocator.FindProjectToSetUp(_root), Is.EqualTo(web));
    }

    [Test]
    public void FindProjectToSetUp_SeveralProjectsBelowRoot_ThrowsUsageExceptionNamingThem()
    {
        Csproj("src/Web/Web.csproj", null);
        Csproj("src/Core/Core.csproj", "random");

        UsageException exception = Assert.Throws<UsageException>(() => WebProjectLocator.FindProjectToSetUp(_root))!;

        Assert.That(exception.Message, Does.Contain(Path.Combine("src", "Web", "Web.csproj")).And.Contain(Path.Combine("src", "Core", "Core.csproj")));
        Assert.That(exception.Hint, Does.Contain("Run the command in the directory of the Umbraco project."));
    }

    [Test]
    public void FindProjectToSetUp_None_ReturnsNull()
    {
        Directory.CreateDirectory(Path.Combine(_root, "src"));

        Assert.That(WebProjectLocator.FindProjectToSetUp(_root), Is.Null);
    }

    [Test]
    public void FindProjectToSetUp_OutsideRepository_SearchesBelowTheCurrentDirectory()
    {
        // Right after 'umbraco new --cloud', which puts the project in src/{Name} and doesn't create a git repository
        Directory.Delete(Path.Combine(_root, ".git"));
        string web = Csproj("src/Web/Web.csproj", null);

        Assert.That(WebProjectLocator.FindProjectToSetUp(_root), Is.EqualTo(web));
    }

    [Test]
    public void FindProjectToSetUp_OutsideRepository_SeveralProjectsBelow_ThrowsUsageExceptionNamingThem()
    {
        Directory.Delete(Path.Combine(_root, ".git"));
        Csproj("src/Web/Web.csproj", null);
        Csproj("src/Core/Core.csproj", null);

        UsageException exception = Assert.Throws<UsageException>(() => WebProjectLocator.FindProjectToSetUp(_root))!;

        Assert.That(exception.Message, Does.Contain(Path.Combine("src", "Web", "Web.csproj")).And.Contain(Path.Combine("src", "Core", "Core.csproj")));
    }

    [Test]
    public void FindProjectToSetUp_OutsideRepository_DoesNotSearchAboveTheCurrentDirectory()
    {
        Directory.Delete(Path.Combine(_root, ".git"));
        Csproj("Web.csproj", null);
        Directory.CreateDirectory(Path.Combine(_root, "empty"));

        Assert.That(WebProjectLocator.FindProjectToSetUp(Path.Combine(_root, "empty")), Is.Null);
    }

    [Test]
    public void FindCloudProject_BelowRoot_FindsTheFixedId()
    {
        Csproj("src/Other/Other.csproj", "random");
        string web = Csproj("src/Web/Web.csproj", $"Umbraco-Cloud-{IdA.ToUpperInvariant()}");
        Csproj("src/Web/bin/Debug/Copy.csproj", $"umbraco-cloud-{IdB}");
        Csproj("src/Web/obj/Copy.csproj", $"umbraco-cloud-{IdB}");
        Csproj("src/Web/node_modules/package/Copy.csproj", $"umbraco-cloud-{IdB}");

        WebProject? project = WebProjectLocator.FindCloudProject(_root);

        Assert.That(project, Is.EqualTo(new WebProject(web, $"Umbraco-Cloud-{IdA.ToUpperInvariant()}", IdA)));
    }

    [Test]
    public void FindCloudProject_CurrentDirectoryProjectHasFixedId_ReturnsItWithoutSearching()
    {
        string web = Csproj("Web.csproj", $"umbraco-cloud-{IdA}");
        Csproj("other/Other.csproj", $"umbraco-cloud-{IdB}");

        Assert.That(WebProjectLocator.FindCloudProject(_root)!.CsprojPath, Is.EqualTo(web));
    }

    [Test]
    public void FindCloudProject_SeveralCsprojsOfTheSameProject_ReturnsTheNearest()
    {
        Csproj("a/b/Deep.csproj", $"umbraco-cloud-{IdA}");
        string near = Csproj("z/Near.csproj", $"umbraco-cloud-{IdA}");

        Assert.That(WebProjectLocator.FindCloudProject(_root)!.CsprojPath, Is.EqualTo(near));
    }

    [Test]
    public void FindCloudProject_SeveralProjects_ThrowsUsageExceptionNamingThem()
    {
        Csproj("a/A.csproj", $"umbraco-cloud-{IdA}");
        Csproj("b/B.csproj", $"umbraco-cloud-{IdB}");

        UsageException exception = Assert.Throws<UsageException>(() => WebProjectLocator.FindCloudProject(_root))!;

        Assert.That(exception.Message, Does.Contain(Path.Combine("a", "A.csproj")).And.Contain(Path.Combine("b", "B.csproj")));
        Assert.That(exception.Hint, Does.Contain("Run the command in the directory of the Umbraco project."));
    }

    [Test]
    public void FindCloudProject_NoFixedId_ReturnsNull()
    {
        Csproj("a/A.csproj", "random");
        Csproj("b/B.csproj", null);

        Assert.That(WebProjectLocator.FindCloudProject(_root), Is.Null);
    }

    [Test]
    public void FindCloudProject_OutsideRepository_SearchesBelowTheCurrentDirectory()
    {
        Directory.Delete(Path.Combine(_root, ".git"));
        string web = Csproj("a/A.csproj", $"umbraco-cloud-{IdA}");

        Assert.That(WebProjectLocator.FindCloudProject(_root)!.CsprojPath, Is.EqualTo(web));
    }

    [Test]
    public void FindCloudProject_OutsideRepository_CsprojBelowIsASymbolicLinkOutsideTheCurrentDirectory_IsSkipped()
    {
        Directory.Delete(Path.Combine(_root, ".git"));
        string outside = Path.Combine(_temp, "outside", "Outside.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        File.WriteAllText(outside, $"<Project><PropertyGroup><UserSecretsId>umbraco-cloud-{IdA}</UserSecretsId></PropertyGroup></Project>");
        AssumeSymbolicLink(Path.Combine(_root, "a", "Link.csproj"), outside);

        Assert.That(WebProjectLocator.FindCloudProject(_root), Is.Null);
    }

    [Test]
    public void FindCloudProject_UnreadableProjectFile_IsSkipped()
    {
        string locked = Csproj("a/Locked.csproj", $"umbraco-cloud-{IdB}");
        string web = Csproj("b/B.csproj", $"umbraco-cloud-{IdA}");

        using var hold = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.That(WebProjectLocator.FindCloudProject(_root)!.CsprojPath, Is.EqualTo(web));
    }

    [Test]
    public void FindCloudProject_DanglingSymbolicLinkInsideTheRepository_IsSkipped()
    {
        string web = Csproj("b/B.csproj", $"umbraco-cloud-{IdA}");
        AssumeSymbolicLink(Path.Combine(_root, "a", "Dangling.csproj"), Path.Combine(_root, "a", "Missing.csproj"));

        Assert.That(WebProjectLocator.FindCloudProject(_root)!.CsprojPath, Is.EqualTo(web));
    }

    [Test]
    public void FindCloudProject_ProjectWithDoctype_IsSkipped()
    {
        string path = Path.Combine(_root, "a", "Bad.csproj");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "<!DOCTYPE Project [<!ENTITY x \"y\">]><Project><PropertyGroup><UserSecretsId>umbraco-cloud-" + IdB + "</UserSecretsId></PropertyGroup></Project>");
        string web = Csproj("b/B.csproj", $"umbraco-cloud-{IdA}");

        Assert.That(WebProjectLocator.FindCloudProject(_root)!.CsprojPath, Is.EqualTo(web));
    }

    private string Csproj(string relativePath, string? userSecretsId)
    {
        string path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string group = userSecretsId is null ? "" : $"<UserSecretsId>{userSecretsId}</UserSecretsId>";
        File.WriteAllText(path, $"<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup>{group}</PropertyGroup></Project>");
        return path;
    }

    /// <summary>
    /// Creates a symbolic link, or makes the test inconclusive where that isn't permitted (Windows without the privilege or developer mode).
    /// </summary>
    internal static void AssumeSymbolicLink(string path, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        bool created;
        try
        {
            File.CreateSymbolicLink(path, target);
            created = true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            created = false;
        }

        Assume.That(created, "Creating a symbolic link isn't permitted here.");
    }

    private static string DotUmbracoText(string baseDirectory, string csproj) => $"[project]\nbase = \"{baseDirectory}\"\ncsproj = \"{csproj}\"\n";
}
