using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class UmbracoCloudEnvironmentComposerTests
{
    private string _directory = null!;
    private Mock<IReporter> _reporter = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        _reporter = new Mock<IReporter>();
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_directory, recursive: true);

    private string Csproj => Path.Combine(_directory, "Site.csproj");

    private const string CloudKey = "Umbraco:Cloud:Deploy:Settings:ApiKey";

    private const string Rule = "/UmbracoCloudEnvironmentComposer.cs";

    private string ComposerPath => Path.Combine(_directory, UmbracoCloudEnvironmentComposer.FileName);

    private string GitignorePath => Path.Combine(_directory, ".gitignore");

    private static string[] Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    [TestCase("Umbraco:Cloud:Deploy:Settings:ApiKey")]
    [TestCase("Umbraco:Cloud:Project:UpstreamEnvironmentWebsiteUrl")]
    [TestCase("umbraco:cloud:deploy:settings:apikey")]
    public void AddIfNeeded_UmbracoCloudKey_AddsTheFile(string key)
    {
        UmbracoCloudEnvironmentComposer.AddIfNeeded(Csproj, ["Umbraco:CMS:Global:Id", key], _directory, _reporter.Object);

        Assert.That(File.ReadAllText(ComposerPath), Is.EqualTo(UmbracoCloudEnvironmentComposer.Content.ReplaceLineEndings()));
        _reporter.Verify(x => x.Info(It.Is<string>(message => message.StartsWith($"Added {UmbracoCloudEnvironmentComposer.FileName}", StringComparison.Ordinal))), Times.Once);
    }

    [TestCase("Umbraco:CMS:Global:Id")]
    [TestCase("Umbraco:CloudFoo:Bar")]
    [TestCase("UMBRACO_DEPLOY_API_SECRET")]
    public void AddIfNeeded_NoUmbracoCloudKey_AddsNothing(string key)
    {
        UmbracoCloudEnvironmentComposer.AddIfNeeded(Csproj, [key], _directory, _reporter.Object);

        Assert.That(Path.Exists(ComposerPath), Is.False);
        _reporter.VerifyNoOtherCalls();
    }

    [Test]
    public void AddIfNeeded_NamesTheFileRelativeToTheCurrentDirectory()
    {
        UmbracoCloudEnvironmentComposer.AddIfNeeded(Csproj, ["Umbraco:Cloud:Deploy:Settings:ApiKey"], Path.GetDirectoryName(_directory)!, _reporter.Object);

        string relative = Path.Combine(Path.GetFileName(_directory), UmbracoCloudEnvironmentComposer.FileName);
        _reporter.Verify(x => x.Info(It.Is<string>(message => message.StartsWith($"Added {relative}", StringComparison.Ordinal))), Times.Once);
    }

    [Test]
    public void AddIfNeeded_NoGitignore_CreatesOneThatIgnoresTheFile()
    {
        UmbracoCloudEnvironmentComposer.AddIfNeeded(Csproj, [CloudKey], _directory, _reporter.Object);

        Assert.That(File.ReadAllText(GitignorePath), Does.StartWith("# Temporary Umbraco Cloud composer"));
        Assert.That(Lines(File.ReadAllText(GitignorePath)), Does.Contain(Rule));
        _reporter.Verify(x => x.Info($"Added {Rule} to .gitignore, so git ignores the temporary composer."), Times.Once);
    }

    [Test]
    public void AddIfNeeded_GitignoreIsASymbolicLink_LeavesItAndAddsNoComposer()
    {
        string target = Path.Combine(_directory, "elsewhere.txt");
        File.WriteAllText(target, "outside\n");
        try
        {
            File.CreateSymbolicLink(GitignorePath, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Assert.Ignore("Creating a symbolic link needs Developer Mode or elevation on Windows.");
        }

        UmbracoCloudEnvironmentComposer.AddIfNeeded(Csproj, [CloudKey], _directory, _reporter.Object);

        Assert.That(File.ReadAllText(target), Is.EqualTo("outside\n"));
        Assert.That(Path.Exists(ComposerPath), Is.False);
        _reporter.Verify(x => x.Warning(It.Is<string>(message => message.Contains("symbolic link", StringComparison.Ordinal)), It.IsAny<string?>()), Times.Once);
    }

    [Test]
    public void AddIfNeeded_ExistingGitignore_AppendsTheRuleKeepingItsLinesAndLineEndings()
    {
        File.WriteAllText(GitignorePath, "/umbraco/Data\r\n/wwwroot/media");

        UmbracoCloudEnvironmentComposer.AddIfNeeded(Csproj, [CloudKey], _directory, _reporter.Object);

        string gitignore = File.ReadAllText(GitignorePath);
        Assert.That(gitignore, Does.StartWith("/umbraco/Data\r\n/wwwroot/media\r\n\r\n# Temporary"));
        Assert.That(gitignore, Does.EndWith($"\r\n{Rule}\r\n"));
        Assert.That(gitignore.Replace("\r\n", string.Empty, StringComparison.Ordinal), Does.Not.Contain('\n'), "only the file's own line endings");
    }

    [TestCase("/UmbracoCloudEnvironmentComposer.cs")]
    [TestCase("UmbracoCloudEnvironmentComposer.cs")]
    [TestCase("  /UmbracoCloudEnvironmentComposer.cs  ")]
    public void AddIfNeeded_RuleAlreadyThere_LeavesTheGitignore(string line)
    {
        string content = $"/umbraco/Data\n{line}\n";
        File.WriteAllText(GitignorePath, content);

        UmbracoCloudEnvironmentComposer.AddIfNeeded(Csproj, [CloudKey], _directory, _reporter.Object);

        Assert.That(File.ReadAllText(GitignorePath), Is.EqualTo(content));
        Assert.That(File.Exists(ComposerPath), Is.True);
        _reporter.Verify(x => x.Info(It.Is<string>(message => message.Contains(".gitignore", StringComparison.Ordinal))), Times.Never);
    }

    [Test]
    public void AddIfNeeded_GitignoreCannotBeWritten_WarnsAndAddsNoComposer()
    {
        Directory.CreateDirectory(GitignorePath);

        Assert.DoesNotThrow(() => UmbracoCloudEnvironmentComposer.AddIfNeeded(Csproj, [CloudKey], _directory, _reporter.Object));

        Assert.That(Path.Exists(ComposerPath), Is.False, "an unignored composer could be committed");
        _reporter.Verify(x => x.Warning(It.Is<string>(message => message.StartsWith($"Couldn't add {UmbracoCloudEnvironmentComposer.FileName}", StringComparison.Ordinal)), It.IsAny<string?>()), Times.Once);
        _reporter.Verify(x => x.Info(It.IsAny<string>()), Times.Never);
    }

    [Test]
    public void AddIfNeeded_CannotBeWritten_WarnsWithoutThrowing()
    {
        string missing = Path.Combine(_directory, "missing", "Site.csproj");

        Assert.DoesNotThrow(() => UmbracoCloudEnvironmentComposer.AddIfNeeded(missing, ["Umbraco:Cloud:Deploy:Settings:ApiKey"], _directory, _reporter.Object));

        _reporter.Verify(x => x.Warning(It.Is<string>(message => message.StartsWith($"Couldn't add {Path.Combine("missing", UmbracoCloudEnvironmentComposer.FileName)}", StringComparison.Ordinal)), It.IsAny<string?>()), Times.Once);
        _reporter.Verify(x => x.Info(It.IsAny<string>()), Times.Never);
    }

    [Test]
    public void Content_IsTemporaryAndOnlyForDevelopment()
    {
        string content = UmbracoCloudEnvironmentComposer.Content;

        Assert.That(content, Does.Contain("TEMPORARY"));
        Assert.That(Lines(content), Does.Contain("#if DEBUG"));
        Assert.That(content.TrimEnd(), Does.EndWith("#endif"), "Release builds compile nothing, so they don't need Umbraco.Deploy.Cloud either");
        Assert.That(content.IndexOf("#if DEBUG", StringComparison.Ordinal), Is.LessThan(content.IndexOf("using ", StringComparison.Ordinal)));
        Assert.That(content, Does.Contain("[ComposeBefore(typeof(UmbracoDeployCloudComposer))]"));
        Assert.That(content, Does.Contain("builder.Config[\"environment\"], \"Development\""));
        Assert.That(content, Does.Contain("Environment.GetEnvironmentVariable(name) is null"), "real environment variables win");
    }
}
