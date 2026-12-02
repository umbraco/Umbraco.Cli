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
    public async Task OldCommand_ReturnsUsageExitCode(params string[] args)
    {
        CliResult result = await CliRunner.RunAsync(args);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unrecognized command or argument"));
        Assert.That(result.Stdout, Does.Not.Contain("[command] [options]"));
    }
}
