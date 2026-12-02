using NUnit.Framework;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

/// <summary>
/// The command names that were replaced when the Umbraco Cloud commands were restructured. They have no aliases, so each one is a usage error,
/// and never the help of its group (which would succeed, so a pipeline step using an old name would pass without doing anything).
/// </summary>
[TestFixture]
public class RemovedCommandsTests
{
    [TestCase("cloud", "configuration", "init")]
    [TestCase("cloud", "deployments", "deploy", "--artifact-id", "a-1", "-e", "dev")]
    [TestCase("cloud", "deployments", "show")]
    [TestCase("cloud", "deployments", "upload", "--file", "x.zip")]
    [TestCase("cloud", "deployments", "artifacts")]
    [TestCase("cloud", "deployments", "status", "d0000000-0000-0000-0000-000000000001")]
    public async Task OldCommand_ReturnsUsageExitCode(params string[] args)
    {
        CliResult result = await CliRunner.RunAsync(args);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("unrecognized command").IgnoreCase);
        Assert.That(result.Stdout, Does.Not.Contain("[command] [options]"));
    }
}
