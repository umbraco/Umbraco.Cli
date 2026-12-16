using NUnit.Framework;
using Umbraco.Cli.Cloud.Pipelines;

namespace Umbraco.Cli.Tests.Cloud.Pipelines;

[TestFixture]
public class PipelineTemplateTests
{
    [Test]
    public void Fill_ReplacesEachKey()
    {
        string result = PipelineTemplate.Fill("a: %%one%%\nb: %%two%% %%one%%\n", new Dictionary<string, string> { ["one"] = "1", ["two"] = "2" });

        Assert.That(result, Is.EqualTo("a: 1\nb: 2 1\n"));
    }

    [Test]
    public void Fill_LeftoverPlaceholder_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => PipelineTemplate.Fill("a: %%one%%\nb: %%two%%\n", new Dictionary<string, string> { ["one"] = "1" }));
    }

    [Test]
    public void Fill_UnusedKey_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => PipelineTemplate.Fill("a: %%one%%\n", new Dictionary<string, string> { ["one"] = "1", ["two"] = "2" }));
    }

    [Test]
    public void Fill_NormalisesCrlf()
    {
        string result = PipelineTemplate.Fill("a: %%one%%\r\nb: c\r\n", new Dictionary<string, string> { ["one"] = "x\r\ny" });

        Assert.That(result, Is.EqualTo("a: x\ny\nb: c\n"));
    }

    [Test]
    public void Render_ReadsTheEmbeddedTemplate()
    {
        string result = PipelineTemplate.Render("github/deploy-job.yml.template", new Dictionary<string, string>
        {
            ["jobId"] = "deploy-live",
            ["alias"] = "live",
            ["needs"] = "build",
            ["setupDotnetVersion"] = "v5",
            ["dotnetVersion"] = "10.0.x",
        });

        Assert.That(result, Does.Contain("  deploy-live:\n"));
        Assert.That(result, Does.Not.Contain("%%"));
    }

    [Test]
    public void Render_MissingTemplate_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => PipelineTemplate.Render("github/nothing.yml.template", new Dictionary<string, string>()));
    }

    [Test]
    public void Quote_EscapesBackslashesAndQuotes()
    {
        Assert.That(PipelineYaml.Quote("a \"b\" \\ c"), Is.EqualTo("\"a \\\"b\\\" \\\\ c\""));
        Assert.That(PipelineYaml.Escape("a \"b\""), Is.EqualTo("a \\\"b\\\""));
    }

    [Test]
    public void Quote_LineBreak_Throws()
    {
        Assert.Throws<ArgumentException>(() => PipelineYaml.Quote("a\nb"));
        Assert.Throws<ArgumentException>(() => PipelineYaml.Escape("a\rb"));
    }

    [Test]
    public void NotDeployedComment_ListsFlexibleAndSkipped()
    {
        var plan = new PipelinePlan("p", [new PipelineTarget("live", "deploy-live", false)], ["qa", "feature"], ["old"]);

        Assert.That(PipelineYaml.NotDeployedComment(plan), Is.EqualTo(
            "# Not deployed (flexible environments): \"qa\", \"feature\"\n# Not deployed (Umbraco Cloud can't deploy to them): \"old\"\n"));
    }

    [Test]
    public void NotDeployedComment_Nothing_IsEmpty()
    {
        var plan = new PipelinePlan("p", [new PipelineTarget("live", "deploy-live", false)], [], []);

        Assert.That(PipelineYaml.NotDeployedComment(plan), Is.Empty);
    }
}
