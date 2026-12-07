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

    private string ComposerPath => Path.Combine(_directory, UmbracoCloudEnvironmentComposer.FileName);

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
        Assert.That(content, Does.Contain("[ComposeBefore(typeof(UmbracoDeployCloudComposer))]"));
        Assert.That(content, Does.Contain("builder.Config[\"environment\"], \"Development\""));
        Assert.That(content, Does.Contain("Environment.GetEnvironmentVariable(name) is null"), "real environment variables win");
    }
}
