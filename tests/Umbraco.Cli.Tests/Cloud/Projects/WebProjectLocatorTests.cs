using NUnit.Framework;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.Cloud.Projects;

[TestFixture]
internal sealed class WebProjectLocatorTests
{
    private const string IdA = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string IdB = "8f2504e0-4f89-11d3-9a0c-0305e82c3302";

    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, recursive: true);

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
    public void FindProject_SeveralCsprojsInCurrentDirectory_ReturnsNull()
    {
        Csproj("A.csproj", null);
        Csproj("B.csproj", null);

        Assert.That(WebProjectLocator.FindProject(_root), Is.Null);
    }

    [Test]
    public void FindCloudProject_BelowRoot_FindsTheFixedId()
    {
        Csproj("src/Other/Other.csproj", "random");
        string web = Csproj("src/Web/Web.csproj", $"Umbraco-Cloud-{IdA.ToUpperInvariant()}");
        Csproj("src/Web/bin/Debug/Copy.csproj", $"umbraco-cloud-{IdB}");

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
    public void FindCloudProject_OutsideRepository_DoesNotSearchBelow()
    {
        Directory.Delete(Path.Combine(_root, ".git"));
        Csproj("a/A.csproj", $"umbraco-cloud-{IdA}");

        Assert.That(WebProjectLocator.FindCloudProject(_root), Is.Null);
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

    private static string DotUmbracoText(string baseDirectory, string csproj) => $"[project]\nbase = \"{baseDirectory}\"\ncsproj = \"{csproj}\"\n";
}
