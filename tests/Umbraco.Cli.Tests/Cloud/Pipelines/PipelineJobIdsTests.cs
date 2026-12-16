using NUnit.Framework;
using Umbraco.Cli.Cloud.Pipelines;

namespace Umbraco.Cli.Tests.Cloud.Pipelines;

[TestFixture]
public class PipelineJobIdsTests
{
    [Test]
    public void Create_GitHub_KeepsHyphensAndReplacesInvalidCharacters()
    {
        Assert.That(PipelineJobIds.Create(["pre-prod", "uat.2"], PipelineProvider.GitHub), Is.EqualTo(new[] { "deploy-pre-prod", "deploy-uat_2" }));
    }

    [Test]
    public void Create_AzureDevOps_ReplacesHyphens()
    {
        Assert.That(PipelineJobIds.Create(["pre-prod", "2live"], PipelineProvider.AzureDevOps), Is.EqualTo(new[] { "Deploy_pre_prod", "Deploy_2live" }));
    }

    [Test]
    public void Create_Clash_AddsSuffix()
    {
        Assert.That(PipelineJobIds.Create(["a.b", "a_b", "a-b"], PipelineProvider.GitHub), Is.EqualTo(new[] { "deploy-a_b", "deploy-a_b_2", "deploy-a-b" }));
        Assert.That(PipelineJobIds.Create(["a.b", "a_b", "a-b"], PipelineProvider.AzureDevOps), Is.EqualTo(new[] { "Deploy_a_b", "Deploy_a_b_2", "Deploy_a_b_3" }));
    }
}
