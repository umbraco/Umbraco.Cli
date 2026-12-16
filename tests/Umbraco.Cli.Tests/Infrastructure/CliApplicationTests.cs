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

    [TestCase(new string[0], "umbraco [command] [options]")]
    [TestCase(new[] { "cloud" }, "umbraco cloud [command] [options]")]
    [TestCase(new[] { "cloud", "configuration" }, "umbraco cloud configuration [command] [options]")]
    [TestCase(new[] { "cloud", "environments" }, "umbraco cloud environments [command] [options]")]
    [TestCase(new[] { "cloud", "deployments" }, "umbraco cloud deployments [command] [options]")]
    [TestCase(new[] { "cloud", "artifacts" }, "umbraco cloud artifacts [command] [options]")]
    [TestCase(new[] { "cloud", "pipelines" }, "umbraco cloud pipelines [command] [options]")]
    [TestCase(new[] { "deploy" }, "umbraco deploy [command] [options]")]
    [TestCase(new[] { "deploy", "schema" }, "umbraco deploy schema [command] [options]")]
    public async Task Group_WithoutSubcommand_ShowsItsHelpOnStdout(string[] args, string usage)
    {
        CliResult result = await CliRunner.RunAsync(args);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.Contain(usage));
        Assert.That(result.Stderr, Is.Empty);
    }

    [Test]
    public async Task Group_WithUnknownSubcommand_ReturnsUsageExitCode()
    {
        CliResult result = await CliRunner.RunAsync("cloud", "deployments", "lst");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stdout, Does.Not.Contain("[command] [options]"));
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
        CliResult result = await CliRunner.RunAsync("cloud", "deployments", "status", "--deployment-id", "42", "-o", "yaml");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
    }

    [Test]
    public async Task AttachedShortOptionValue_IsRefused()
    {
        // POSIX bundling is off: -ojson isn't split into -o json
        CliResult result = await CliRunner.RunAsync("cloud", "deployments", "status", "--deployment-id", "42", "-ojson");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Run with --help for usage."));
        Assert.That(result.Stderr, Does.Not.Contain("No Umbraco Cloud project ID was specified."));
        Assert.That(result.Stdout, Is.Empty);
    }

    [TestCase("deploy", "init", "--client-secret=hunter2")]
    [TestCase("deploy", "init", "--client-secret:hunter2")]
    [TestCase("deploy", "init", "--client-secret", "hunter2")]
    [TestCase("cloud", "deployments", "status", "--deployment-id", "42", "--client-secret", "hunter2")]
    public async Task UnrecognizedOption_IsNamedWithoutItsValue(params string[] args)
    {
        CliResult result = await CliRunner.RunAsync(args);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Unrecognized option --client-secret."));
        Assert.That(result.Stderr + result.Stdout, Does.Not.Contain("hunter2"));
    }

    [TestCase("deploy", "init", "hunter2")]
    [TestCase("deploy", "init", "-pHunter2")]
    [TestCase("deploy", "init", "--Hunter2")]
    [TestCase("deploy", "init", "--", "hunter2")]
    [TestCase("--x", "hunter2", "new", "--name", "MySite")]
    [TestCase("cloud", "deployments", "status", "--deployment-id", "42", "-ohunter2")]
    public async Task UnrecognizedToken_IsNotRepeated(params string[] args)
    {
        CliResult result = await CliRunner.RunAsync(args);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("(not repeated, as it may be a value)").Or.Contain("(not repeated, as they may be values)"));
        Assert.That(result.Stderr + result.Stdout, Does.Not.Contain("unter2"));
    }

    [Test]
    public async Task CloudPrepare_IsAnUnknownCommand()
    {
        CliResult result = await CliRunner.RunAsync("cloud", "prepare", "--no-build");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Run with --help for usage."));
    }

    [Test]
    public void GetErrorMessages_NamesOptionsOnceAndCountsTheOtherTokens()
    {
        var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);
        ParseResult parseResult = application.Parse(["deploy", "init", "--client-secret", "hunter2", "--api-key=secret", "--client-secret", "hunter3"]);

        IReadOnlyList<string> messages = CliApplication.GetErrorMessages(parseResult);

        Assert.That(messages, Is.EqualTo(new[]
        {
            "Unrecognized options --client-secret, --api-key.",
            "2 unrecognized commands or arguments (not repeated, as they may be values).",
        }));
    }

    [Test]
    public void GetErrorMessages_KeepsOtherErrors()
    {
        var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);
        ParseResult parseResult = application.Parse(["cloud", "deployments", "swap", "nonsense"]);

        IReadOnlyList<string> messages = CliApplication.GetErrorMessages(parseResult);

        Assert.That(messages, Has.Count.EqualTo(2));
        Assert.That(messages[0], Does.Not.Contain("nonsense").And.Contain("--environment"));
        Assert.That(messages[1], Is.EqualTo("Unrecognized command or argument (not repeated, as it may be a value)."));
    }

    [Test]
    public void LongOptionNameInAnotherCase_IsReadAsTheOption()
    {
        var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);

        ParseResult parseResult = application.Parse(["cloud", "artifacts", "create", "--file", "site.zip", "--Description", "Build 42", "--VERSION=42", "--Output", "json"]);

        Assert.That(parseResult.Errors, Is.Empty);
        Assert.That(parseResult.GetValue<string>("--description"), Is.EqualTo("Build 42"));
        Assert.That(parseResult.GetValue<string>("--version"), Is.EqualTo("42"));
        Assert.That(parseResult.GetValue<string>("--output"), Is.EqualTo("json"), "a global option too");
    }

    [Test]
    public void ShortOptionNameInAnotherCase_IsStillAnError()
    {
        // -c and -C could be different options, so short names stay case-sensitive
        var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);

        ParseResult parseResult = application.Parse(["cloud", "artifacts", "create", "--project", "src", "-C", "Debug"]);

        Assert.That(parseResult.Errors, Is.Not.Empty);
    }

    [Test]
    public void LongOptionNameInAnotherCase_ThatIsntAnOptionOfTheCommand_IsStillAnError()
    {
        var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);

        ParseResult parseResult = application.Parse(["cloud", "artifacts", "create", "--file", "site.zip", "--Environment", "dev"]);

        Assert.That(parseResult.Errors, Is.Not.Empty);
    }

    [Test]
    public void TokensAfterTheSeparator_AreForwardedAsTyped()
    {
        // umbraco new forwards the tokens after -- to dotnet new, whose options are its own
        var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);

        ParseResult parseResult = application.Parse(["new", "--name", "MySite", "--", "--Name", "Other"]);

        Assert.That(parseResult.GetValue<string>("--name"), Is.EqualTo("MySite"));
        Assert.That(parseResult.Tokens.Count(token => token.Value == "--Name"), Is.EqualTo(1), "the forwarded --Name isn't changed to umbraco new's --name");
    }

    [Test]
    public void LongOptionNameInAnotherCase_BeforeTheSeparatorOfUmbracoNew_IsReadAsTheOption()
    {
        // umbraco new's template options argument takes any token, so --Name lands there rather than among the unmatched tokens
        var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);

        ParseResult parseResult = application.Parse(["new", "--Name", "MySite", "--Cloud", "--NO-BUILD", "--Version=17", "--", "--Name", "Other"]);

        Assert.That(parseResult.Errors, Is.Empty);
        Assert.That(parseResult.GetValue<string>("--name"), Is.EqualTo("MySite"));
        Assert.That(parseResult.GetValue<bool>("--cloud"), Is.True);
        Assert.That(parseResult.GetValue<bool>("--no-build"), Is.True);
        Assert.That(parseResult.GetValue<string>("--version"), Is.EqualTo("17"));
        Assert.That(parseResult.GetValue<string[]>("template-options"), Is.EqualTo(new[] { "--Name", "Other" }), "the tokens after -- are forwarded as typed");
    }

    [Test]
    public void LongOptionNameInAnotherCase_ThatIsntAnOptionOfUmbracoNew_IsLeftAsTyped()
    {
        var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);

        ParseResult parseResult = application.Parse(["new", "--name", "MySite", "--Framework", "net10.0"]);

        Assert.That(parseResult.GetValue<string[]>("template-options"), Is.EqualTo(new[] { "--Framework", "net10.0" }), "refused by umbraco new, as before --");
    }

    [Test]
    public void OptionValue_SpelledAsALongOptionNameInAnotherCase_IsNotChanged()
    {
        // --Version is the value of --description, and also typed again as an option: the value must stay as typed
        var application = new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null);

        ParseResult parseResult = application.Parse(["cloud", "artifacts", "create", "--file", "site.zip", "--description", "--Version", "--Version", "42"]);

        Assert.That(parseResult.GetValue<string>("--description"), Is.EqualTo("--Version"));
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

            ParseResult existing = application.Parse(["cloud", "deployments", "status", "--environment", $"@{responseFile}"]);
            ParseResult missing = application.Parse(["cloud", "deployments", "status", "--environment", "@something"]);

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
        // An empty repository of its own, so no project file in the temp folder can be found
        string directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(directory, ".git"));
        try
        {
            CliResult result = await CliRunner.RunAsync(new FakeEnvironment(directory), null, "cloud", "deployments", "status", "--deployment-id", "42");

            Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
            Assert.That(result.Stderr, Does.Contain("error: No connected Umbraco Cloud project was found.").And.Contain("umbraco cloud configuration connect"));
            Assert.That(result.Stdout, Is.Empty);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
