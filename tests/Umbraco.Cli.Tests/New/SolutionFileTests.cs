using NUnit.Framework;
using Umbraco.Cli.New;

namespace Umbraco.Cli.Tests.New;

[TestFixture]
public class SolutionFileTests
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
    public void AddSolutionItems_AddsASortedFolderFirst()
    {
        string slnx = Path.Combine(_directory, "Site.slnx");
        File.WriteAllText(slnx, "<Solution>\n  <Folder Name=\"/src/\">\n    <Project Path=\"src/Site/Site.csproj\" />\n  </Folder>\n</Solution>\n");

        SolutionFile.AddSolutionItems(slnx, ["README.md", ".umbraco", "README.md"]);

        Assert.That(File.ReadAllText(slnx), Is.EqualTo(
            "<Solution>\n" +
            "  <Folder Name=\"/Solution Items/\">\n" +
            "    <File Path=\".umbraco\" />\n" +
            "    <File Path=\"README.md\" />\n" +
            "  </Folder>\n" +
            "  <Folder Name=\"/src/\">\n" +
            "    <Project Path=\"src/Site/Site.csproj\" />\n" +
            "  </Folder>\n" +
            "</Solution>\n"));
    }

    [Test]
    public void AddSolutionItems_Again_KeepsTheFolderSorted()
    {
        string slnx = Path.Combine(_directory, "Site.slnx");
        File.WriteAllText(slnx, "<Solution>\n  <Folder Name=\"/src/\">\n    <Project Path=\"src/Site/Site.csproj\" />\n  </Folder>\n</Solution>\n");

        SolutionFile.AddSolutionItems(slnx, ["Directory.Packages.props", ".gitignore"]);
        SolutionFile.AddSolutionItems(slnx, ["README.md", ".umbraco"]);

        Assert.That(File.ReadAllText(slnx), Does.Contain(
            "  <Folder Name=\"/Solution Items/\">\n" +
            "    <File Path=\".gitignore\" />\n" +
            "    <File Path=\".umbraco\" />\n" +
            "    <File Path=\"Directory.Packages.props\" />\n" +
            "    <File Path=\"README.md\" />\n" +
            "  </Folder>\n"));
    }
}
