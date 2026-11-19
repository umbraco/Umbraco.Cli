using System.CommandLine;
using System.CommandLine.Parsing;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Init;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud.Init;

[TestFixture]
internal class ForwardedTemplateOptionsTests
{
    [Test]
    public void Parser_KeepsTheDoubleDashToken()
    {
        // Get relies on the parser recording the first -- in ParseResult.Tokens (guards a System.CommandLine upgrade)
        ParseResult parseResult = Parse("cloud", "init", "--name", "MySite", "--", "--a", "--", "--b");

        Assert.That(parseResult.Errors, Is.Empty);
        Token[] doubleDashes = parseResult.Tokens.Where(token => token.Type == TokenType.DoubleDash).ToArray();
        Assert.That(doubleDashes, Has.Length.EqualTo(1));
        Assert.That(parseResult.Tokens.SkipWhile(token => token.Type != TokenType.DoubleDash).Skip(1).Select(token => token.Value), Is.EqualTo(new[] { "--a", "--", "--b" }));
    }

    [Test]
    public void Get_ReturnsTheTokensAfterTheFirstDoubleDash()
    {
        ParseResult parseResult = Parse("cloud", "init", "--name", "MySite", "--", "--a", "--", "--b");

        Assert.That(ForwardedTemplateOptions.Get(parseResult, TemplateOptions(parseResult)), Is.EqualTo(new[] { "--a", "--", "--b" }));
    }

    [Test]
    public void Get_RefusesTokensBeforeTheDoubleDash()
    {
        ParseResult parseResult = Parse("cloud", "init", "--name", "MySite", "--nme", "hunter2", "--", "--a");

        UsageException exception = Assert.Throws<UsageException>(() => ForwardedTemplateOptions.Get(parseResult, TemplateOptions(parseResult)))!;
        Assert.That(exception.Message, Does.StartWith("Unknown option --nme."));
        Assert.That(exception.Message + exception.Hint, Does.Not.Contain("hunter2"));
    }

    private static ParseResult Parse(params string[] args) => new CliApplication(new FakeEnvironment(), TextWriter.Null, TextWriter.Null).Parse(args);

    private static Argument<string[]> TemplateOptions(ParseResult parseResult) => parseResult.CommandResult.Command.Arguments.OfType<Argument<string[]>>().Single();
}
