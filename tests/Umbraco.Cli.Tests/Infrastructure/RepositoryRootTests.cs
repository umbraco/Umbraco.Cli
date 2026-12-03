using NUnit.Framework;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
internal sealed class RepositoryRootTests
{
    private string _directory = null!;

    [SetUp]
    public void SetUp() => _directory = Directory.CreateTempSubdirectory("umbraco-cli-repository-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_directory, recursive: true);

    [Test]
    public void Find_GitDirectoryAbove_ReturnsItsParent()
    {
        Directory.CreateDirectory(Path.Combine(_directory, ".git"));
        string sub = Directory.CreateDirectory(Path.Combine(_directory, "src", "Site")).FullName;

        Assert.That(RepositoryRoot.Find(sub), Is.EqualTo(_directory));
    }

    [Test]
    public void Find_GitFileOfAWorktreeAbove_ReturnsItsParent()
    {
        File.WriteAllText(Path.Combine(_directory, ".git"), "gitdir: /elsewhere/.git/worktrees/site");
        string sub = Directory.CreateDirectory(Path.Combine(_directory, "src", "Site")).FullName;

        Assert.That(RepositoryRoot.Find(sub), Is.EqualTo(_directory));
    }
}
