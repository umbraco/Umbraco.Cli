using NUnit.Framework;
using Umbraco.Cli.Cloud.Pipelines;
using Umbraco.Cli.Tests.TestHelpers;
using static Umbraco.Cli.Tests.Cloud.Pipelines.PipelineFixtures;

namespace Umbraco.Cli.Tests.Cloud.Pipelines;

[TestFixture]
public class GitHubActionsWorkflowTests
{
    private readonly GitHubActionsWorkflow _workflow = new();

    [TestCase("one-environment")]
    [TestCase("three-environments")]
    [TestCase("rolling-update-on-live")]
    [TestCase("global-json")]
    [TestCase("hyphenated-aliases")]
    public void Write_MatchesTheReviewedCopy(string name)
    {
        ExpectedFile.AssertMatches(_workflow.Write(FileInput(name, PipelineProvider.GitHub)), $"github-{name}.yml");
    }

    [Test]
    public void RelativePath_IsTheWorkflowsFolder()
    {
        Assert.That(_workflow.RelativePath, Is.EqualTo(".github/workflows/umbraco-cloud.yml"));
        Assert.That(PipelineFiles.For(PipelineProvider.GitHub), Is.InstanceOf<GitHubActionsWorkflow>());
    }

    [Test]
    public void Write_IsLfOnly()
    {
        Assert.That(_workflow.Write(FileInput("rolling-update-on-live", PipelineProvider.GitHub)), Does.Not.Contain('\r'));
    }

    [Test]
    public void Write_OnlyReadsTheApiKeyFromSecrets()
    {
        string workflow = _workflow.Write(FileInput("rolling-update-on-live", PipelineProvider.GitHub));

        string[] keyLines = [.. workflow.Split('\n').Where(line => line.TrimStart().StartsWith('#') is false && line.Contains("UMBRACO_CLOUD_API_KEY:", StringComparison.Ordinal))];
        Assert.That(keyLines, Is.Not.Empty);
        Assert.That(keyLines, Has.All.EndsWith("UMBRACO_CLOUD_API_KEY: ${{ secrets.UMBRACO_CLOUD_API_KEY }}"));
    }

    [Test]
    public void SetupSteps_NameTheSecretAndTheLastEnvironment()
    {
        PipelineFileInput input = FileInput("three-environments", PipelineProvider.GitHub);

        Assert.That(_workflow.SetupSteps(input.Plan), Is.EqualTo(new[]
        {
            "Add the repository secret UMBRACO_CLOUD_API_KEY: the CI/CD API key from the Cloud Portal.",
            "Add required reviewers to the GitHub environment \"live\" to approve deployments to it.",
        }));
    }
}
