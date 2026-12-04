using Microsoft.Extensions.Time.Testing;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Artifacts;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class ArtifactPublisherTests
{
    private string _directory = null!;
    private string _project = null!;
    private string _output = null!;
    private Mock<IDotnetCli> _dotnet = null!;
    private FakeTimeProvider _timeProvider = null!;
    private StringWriter _stderr = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        _project = Path.Combine(_directory, "src", "Site", "Site.csproj");
        _output = Path.Combine(_directory, "out");
        _dotnet = new Mock<IDotnetCli>(MockBehavior.Strict);
        _timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 3, 10, 0, 0, TimeSpan.Zero));
        _stderr = new StringWriter();
    }

    private ArtifactPublisher CreatePublisher(bool verbose = false)
        => new(_dotnet.Object, new FakeEnvironment(_directory), new PlainReporter(_stderr, _timeProvider, verbose), _timeProvider);

    private void SetupPublish(string configuration, ProcessResult result, Action<Action<string>>? during = null)
        => _dotnet.Setup(x => x.PublishAsync(_project, configuration, _output, It.IsAny<Action<string>>(), It.IsAny<CancellationToken>()))
            .Returns((string _, string _, string _, Action<string> onLine, CancellationToken _) =>
            {
                during?.Invoke(onLine);
                return Task.FromResult(result);
            });

    [Test]
    public async Task PublishAsync_NoConfiguration_PublishesInRelease()
    {
        SetupPublish("Release", new ProcessResult(0, "", ""));

        await CreatePublisher().PublishAsync(_project, null, _output, CancellationToken.None);

        _dotnet.Verify(x => x.PublishAsync(_project, "Release", _output, It.IsAny<Action<string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task PublishAsync_Configuration_IsPassedOn()
    {
        SetupPublish("Debug", new ProcessResult(0, "", ""));

        await CreatePublisher().PublishAsync(_project, "Debug", _output, CancellationToken.None);

        _dotnet.Verify(x => x.PublishAsync(_project, "Debug", _output, It.IsAny<Action<string>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task PublishAsync_ReportsWhatItPublishesAndHowLongItTook()
    {
        SetupPublish("Release", new ProcessResult(0, "", ""), _ => _timeProvider.Advance(TimeSpan.FromSeconds(72)));

        await CreatePublisher().PublishAsync(_project, null, _output, CancellationToken.None);

        string stderr = _stderr.ToString();
        string publishing = $"Publishing {Path.Combine("src", "Site", "Site.csproj")} (Release).";
        string published = $"Published in {Durations.Format(TimeSpan.FromSeconds(72))}.";
        Assert.That(stderr, Does.Contain(publishing).And.Contain(published));
        Assert.That(stderr.IndexOf(publishing, StringComparison.Ordinal), Is.LessThan(stderr.IndexOf(published, StringComparison.Ordinal)));
    }

    [Test]
    public async Task PublishAsync_Verbose_ForwardsEachOutputLine()
    {
        SetupPublish("Release", new ProcessResult(0, "", ""), onLine =>
        {
            onLine("Restore complete");
            onLine("Site -> /tmp/x");
        });

        await CreatePublisher(verbose: true).PublishAsync(_project, null, _output, CancellationToken.None);

        Assert.That(_stderr.ToString(), Does.Contain("Restore complete").And.Contain("Site -> /tmp/x"));
    }

    [Test]
    public async Task PublishAsync_NotVerbose_DoesNotShowOutputLines()
    {
        SetupPublish("Release", new ProcessResult(0, "", ""), onLine => onLine("Restore complete"));

        await CreatePublisher().PublishAsync(_project, null, _output, CancellationToken.None);

        Assert.That(_stderr.ToString(), Does.Not.Contain("Restore complete"));
    }

    [Test]
    public void PublishAsync_Fails_ThrowsWithTheErrorLinesAndHint()
    {
        const string first = "a.cs(1,1): error CS2: x [Site.csproj]";
        const string second = "b.cs(2,2): error CS3: y [Site.csproj]";
        SetupPublish("Release", new ProcessResult(1, $"Restore complete\n{first}\n{second}\nBuild FAILED.\n", ""));

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreatePublisher().PublishAsync(_project, null, _output, CancellationToken.None))!;

        Assert.That(exception.ExitCode, Is.EqualTo(ExitCodes.Error));
        Assert.That(exception.Message, Does.StartWith("dotnet publish failed (exit code 1):").And.Contain(first).And.Contain(second));
        Assert.That(exception.Message, Does.Not.Contain("Restore complete"));
        Assert.That(exception.Hint, Is.EqualTo("Run with --verbose to see the full output of dotnet publish."));
    }

    [Test]
    public void PublishAsync_ErrorOnlyInStandardError_IsInTheMessage()
    {
        SetupPublish("Release", new ProcessResult(1, "Restore complete\n", "MSBUILD : error MSB1009: Project file does not exist.\n"));

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreatePublisher().PublishAsync(_project, null, _output, CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("MSB1009"));
    }

    [Test]
    public void PublishAsync_FailsWithoutOutput_SaysSo()
    {
        SetupPublish("Release", new ProcessResult(1, "", ""));

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreatePublisher().PublishAsync(_project, null, _output, CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("dotnet publish failed (exit code 1) without any output."));
    }

    [Test]
    public void ErrorLines_KeepsDistinctErrorLinesInOrder()
    {
        string output = string.Join(
            '\n',
            "Restore complete",
            "a.cs(1,1): warning CS1: w",
            "  a.cs(1,1): error CS2: x [Site.csproj]",
            "b.cs(2,2): error CS3: y [Site.csproj]",
            "Build FAILED.",
            "a.cs(1,1): error CS2: x [Site.csproj]",
            "b.cs(2,2): error CS3: y [Site.csproj]");

        Assert.That(ArtifactPublisher.ErrorLines(output), Is.EqualTo(new[] { "a.cs(1,1): error CS2: x [Site.csproj]", "b.cs(2,2): error CS3: y [Site.csproj]" }));
    }

    [Test]
    public void ErrorLines_MoreThanTheMaximum_KeepsTheFirstTwenty()
    {
        string[] errors = Enumerable.Range(1, 25).Select(i => $"a.cs({i},1): error CS{i}: x").ToArray();

        Assert.That(ArtifactPublisher.ErrorLines(string.Join('\n', errors)), Is.EqualTo(errors.Take(20)));
    }

    [Test]
    public void ErrorLines_NoErrorLines_GivesTheLastTwentyNonEmptyLines()
    {
        string[] lines = Enumerable.Range(1, 30).Select(i => $"line {i}").ToArray();

        Assert.That(ArtifactPublisher.ErrorLines(string.Join("\n\n", lines)), Is.EqualTo(lines.Skip(10)));
    }
}
