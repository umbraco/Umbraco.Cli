using NUnit.Framework;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Tests.Infrastructure;

/// <summary>
/// Runs the real git and dotnet executables.
/// </summary>
[TestFixture]
[Category("Integration")]
public class ProcessIntegrationTests
{
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void TearDown()
    {
        // git makes its object files read-only
        foreach (string file in Directory.EnumerateFiles(_directory, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public async Task Git_ListsTrackedAndUntrackedButNotIgnoredFiles()
    {
        var runner = new ProcessRunner();
        await RunGitAsync(runner, "init", "-q");
        File.WriteAllText(Path.Combine(_directory, ".gitignore"), "bin/\n");
        File.WriteAllText(Path.Combine(_directory, "Site.csproj"), "<Project />");
        Directory.CreateDirectory(Path.Combine(_directory, "bin"));
        File.WriteAllText(Path.Combine(_directory, "bin", "Site.dll"), "binary");

        IReadOnlyList<string> files = await new Git(runner).ListFilesAsync(_directory, CancellationToken.None);

        Assert.That(files, Is.EquivalentTo(new[] { ".gitignore", "Site.csproj" }));
    }

    [Test]
    public async Task Git_GetsHeadSubject()
    {
        var runner = new ProcessRunner();
        await RunGitAsync(runner, "init", "-q");
        File.WriteAllText(Path.Combine(_directory, "a.txt"), "a");
        await RunGitAsync(runner, "add", ".");
        await RunGitAsync(runner, "-c", "user.name=Test", "-c", "user.email=test@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "Add a");

        Assert.That(await new Git(runner).GetHeadSubjectAsync(_directory, CancellationToken.None), Is.EqualTo("Add a"));
    }

    [Test]
    public async Task Dotnet_ReportsSdkVersion10OrLater()
    {
        string version = await new DotnetCli(new ProcessRunner()).GetSdkVersionAsync(_directory, CancellationToken.None);

        Assert.DoesNotThrow(() => Umbraco.Cli.Deploy.ProjectDetection.DeployPackageDetector.EnsureSupportedSdk(version));
    }

    [Test]
    public void Dotnet_PackageListOutputIsUnderstood()
    {
        // A project without packages restores offline; detection then reports that Umbraco Deploy is missing
        string project = Path.Combine(_directory, "Site.csproj");
        File.WriteAllText(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        var detector = new Umbraco.Cli.Deploy.ProjectDetection.DeployPackageDetector(new DotnetCli(new ProcessRunner()));

        UsageException exception = Assert.ThrowsAsync<UsageException>(() => detector.DetectAsync(project, interactive: false, CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("doesn't reference Umbraco.Deploy.OnPrem or Umbraco.Deploy.Cloud"));
    }

    [Test]
    public void ProcessRunner_MissingExecutable_ThrowsCliException()
        => Assert.ThrowsAsync<CliException>(() => new ProcessRunner().RunAsync("umbraco-cli-missing-executable", [], _directory, CancellationToken.None));

    [TestCase(true)]
    [TestCase(false)]
    public async Task ProcessRunner_DoesNotPassTheApiKeyToTheChild(bool streamed)
    {
        string? previousKey = Environment.GetEnvironmentVariable("UMBRACO_CLOUD_API_KEY");
        string? previousOther = Environment.GetEnvironmentVariable("UMBRACO_CLI_TEST_OTHER");
        Environment.SetEnvironmentVariable("UMBRACO_CLOUD_API_KEY", "secret-value");
        Environment.SetEnvironmentVariable("UMBRACO_CLI_TEST_OTHER", "other-value");
        try
        {
            (string fileName, string[] arguments) = EchoVariablesCommand();
            var runner = new ProcessRunner();

            ProcessResult result = streamed
                ? await runner.RunAsync(fileName, arguments, _directory, _ => { }, CancellationToken.None)
                : await runner.RunAsync(fileName, arguments, _directory, CancellationToken.None);

            Assert.That(result.StandardOutput, Does.Not.Contain("secret-value"));
            Assert.That(result.StandardOutput, Does.Contain("other-value"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("UMBRACO_CLOUD_API_KEY", previousKey);
            Environment.SetEnvironmentVariable("UMBRACO_CLI_TEST_OTHER", previousOther);
        }
    }

    [Test]
    public async Task ProcessRunner_OnOutputLine_GetsEachLineAndStillReturnsTheOutput()
    {
        (string fileName, string[] arguments) = OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/c", "echo one&& echo two" })
            : ("sh", new[] { "-c", "echo one; echo two" });
        var lines = new List<string>();

        ProcessResult result = await new ProcessRunner().RunAsync(fileName, arguments, _directory, lines.Add, CancellationToken.None);

        Assert.That(lines, Is.EqualTo(new[] { "one", "two" }));
        Assert.That(result.StandardOutput, Does.Contain("one").And.Contain("two"));
    }

    [Test]
    public async Task ProcessRunner_OnOutputLine_ThatThrows_DoesNotHangAndRethrows()
    {
        // Well over a pipe buffer of output, so a reader that stopped draining would block the child
        (string fileName, string[] arguments) = OperatingSystem.IsWindows()
            ? ("cmd.exe", new[] { "/c", "for /l %i in (1,1,20000) do @echo line %i of padding to fill the pipe buffer" })
            : ("sh", new[] { "-c", "i=0; while [ $i -lt 20000 ]; do echo \"line $i of padding to fill the pipe buffer\"; i=$((i+1)); done" });
        var failure = new InvalidOperationException("callback failed");

        Task<ProcessResult> run = new ProcessRunner().RunAsync(fileName, arguments, _directory, _ => throw failure, CancellationToken.None);

        Task finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(30)));
        Assert.That(finished, Is.SameAs(run), "RunAsync hung after the callback threw");
        InvalidOperationException? thrown = Assert.ThrowsAsync<InvalidOperationException>(() => run);
        Assert.That(thrown, Is.SameAs(failure));
    }

    [Test]
    public async Task DotnetCli_Publish_FailsWithoutThrowing()
    {
        string project = Path.Combine(_directory, "Site.csproj");
        File.WriteAllText(project, "<Project />");
        var lines = new List<string>();

        ProcessResult result = await new DotnetCli(new ProcessRunner()).PublishAsync(project, "Release", Path.Combine(_directory, "out"), lines.Add, CancellationToken.None);

        Assert.That(result.ExitCode, Is.Not.Zero);
        Assert.That(lines, Is.Not.Empty);
    }

    private static (string FileName, string[] Arguments) EchoVariablesCommand()
        => OperatingSystem.IsWindows()
            ? ("cmd.exe", ["/c", "echo [%UMBRACO_CLOUD_API_KEY%][%UMBRACO_CLI_TEST_OTHER%]"])
            : ("sh", ["-c", "echo \"[$UMBRACO_CLOUD_API_KEY][$UMBRACO_CLI_TEST_OTHER]\""]);

    private async Task RunGitAsync(ProcessRunner runner, params string[] arguments)
    {
        ProcessResult result = await runner.RunAsync("git", arguments, _directory, CancellationToken.None);
        Assert.That(result.ExitCode, Is.Zero, result.StandardError);
    }
}
