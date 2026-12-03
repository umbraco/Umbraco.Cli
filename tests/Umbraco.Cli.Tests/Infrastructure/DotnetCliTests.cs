using Moq;
using NUnit.Framework;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
internal sealed class DotnetCliTests
{
    private readonly List<(string FileName, string[] Arguments, string Directory)> _runs = [];
    private Mock<IProcessRunner> _runner = null!;

    [SetUp]
    public void SetUp()
    {
        _runs.Clear();
        _runner = new Mock<IProcessRunner>();
        _runner
            .Setup(x => x.RunAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback((string fileName, IReadOnlyList<string> arguments, string directory, CancellationToken _) => _runs.Add((fileName, [.. arguments], directory)))
            .ReturnsAsync(new ProcessResult(0, "10.0.100\n", string.Empty));
    }

    [Test]
    public async Task GetSdkVersionAsync_RunsDotnetVersion()
    {
        string version = await new DotnetCli(_runner.Object).GetSdkVersionAsync("/repo", CancellationToken.None);

        Assert.That(version, Is.EqualTo("10.0.100"));
        Assert.That(_runs.Single().FileName, Is.EqualTo("dotnet"));
        Assert.That(_runs.Single().Arguments, Is.EqualTo(new[] { "--version" }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ListPackagesAsync_ListsTransitivePackagesAsJson(bool interactive)
    {
        string project = Path.Combine(Path.GetTempPath(), "repo", "Site.csproj");

        await new DotnetCli(_runner.Object).ListPackagesAsync(project, interactive, CancellationToken.None);

        string[] expected = ["package", "list", "--project", project, "--include-transitive", "--format", "json", .. interactive ? ["--interactive"] : Array.Empty<string>()];
        Assert.That(_runs.Single().FileName, Is.EqualTo("dotnet"));
        Assert.That(_runs.Single().Arguments, Is.EqualTo(expected));
        Assert.That(_runs.Single().Directory, Is.EqualTo(Path.GetDirectoryName(project)));
    }

    [Test]
    public async Task RunAsync_RunsDotnetWithTheArguments()
    {
        await new DotnetCli(_runner.Object).RunAsync(["build", "Site.csproj"], "/repo", CancellationToken.None);

        Assert.That(_runs.Single().FileName, Is.EqualTo("dotnet"));
        Assert.That(_runs.Single().Arguments, Is.EqualTo(new[] { "build", "Site.csproj" }));
        Assert.That(_runs.Single().Directory, Is.EqualTo("/repo"));
    }
}
