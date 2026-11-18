using System.CommandLine;
using System.Reflection;
using NUnit.Framework;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
public class CliApplicationTests
{
    [Test]
    public async Task Help_ListsCommandGroups()
    {
        CliResult result = await CliRunner.RunAsync("--help");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("umbraco [command] [options]").And.Contain("cloud").And.Contain("deploy"));
    }

    [Test]
    public void PackageTags_IncludeEachCommandGroup()
    {
        string[] tags = typeof(CliApplication).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "PackageTags")
            .Value!
            .Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Command rootCommand = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null).CreateRootCommand();

        // A new product or service with commands needs its own tag (PackageTags in Directory.Build.props)
        Assert.That(tags, Is.SupersetOf(rootCommand.Subcommands.Select(command => command.Name)));
    }

    [Test]
    public async Task SubcommandHelp_UsesTheToolCommandName()
    {
        CliResult result = await CliRunner.RunAsync("deploy", "init", "--help");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain("umbraco deploy init [options]"));
    }

    [Test]
    public async Task UnknownCommand_ReturnsUsageExitCode()
    {
        CliResult result = await CliRunner.RunAsync("nonsense");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("error:"));
    }

    [Test]
    public async Task InvalidOutputFormat_ReturnsUsageExitCode()
    {
        CliResult result = await CliRunner.RunAsync("cloud", "deployments", "show", "42", "-o", "yaml");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
    }

    [Test]
    public async Task AttachedShortOptionValue_IsRefused()
    {
        // POSIX bundling is off: -ojson isn't split into -o json
        CliResult result = await CliRunner.RunAsync("cloud", "deployments", "show", "42", "-ojson");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Run with --help for usage."));
        Assert.That(result.Stderr, Does.Not.Contain("No Umbraco Cloud project ID was specified."));
        Assert.That(result.Stdout, Is.Empty);
    }

    [Test]
    public void OptionValueStartingWithAt_IsTakenLiterally()
    {
        // Response files are off: @file is a value, not a file whose contents are spliced in
        string responseFile = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}.rsp");
        File.WriteAllText(responseFile, "--help");
        try
        {
            var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);

            ParseResult existing = application.Parse(["cloud", "deployments", "show", "--environment", $"@{responseFile}"]);
            ParseResult missing = application.Parse(["cloud", "deployments", "show", "--environment", "@something"]);

            Assert.That(existing.Errors, Is.Empty);
            Assert.That(existing.GetValue<string>("--environment"), Is.EqualTo($"@{responseFile}"));
            Assert.That(missing.Errors, Is.Empty);
            Assert.That(missing.GetValue<string>("--environment"), Is.EqualTo("@something"));
        }
        finally
        {
            File.Delete(responseFile);
        }
    }

    [Test]
    public async Task MissingCredentials_ReturnsUsageExitCodeWithHint()
    {
        CliResult result = await CliRunner.RunAsync("cloud", "deployments", "show", "42");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("error: No Umbraco Cloud project ID was specified.").And.Contain("UMBRACO_CLOUD_PROJECT_ID"));
        Assert.That(result.Stdout, Is.Empty);
    }
}
