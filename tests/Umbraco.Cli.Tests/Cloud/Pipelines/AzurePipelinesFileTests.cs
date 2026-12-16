using NUnit.Framework;
using Umbraco.Cli.Cloud.Pipelines;
using Umbraco.Cli.Tests.TestHelpers;
using static Umbraco.Cli.Tests.Cloud.Pipelines.PipelineFixtures;

namespace Umbraco.Cli.Tests.Cloud.Pipelines;

[TestFixture]
public class AzurePipelinesFileTests
{
    private readonly AzurePipelinesFile _file = new();

    [TestCase("one-environment")]
    [TestCase("three-environments")]
    [TestCase("rolling-update-on-live")]
    [TestCase("global-json")]
    [TestCase("hyphenated-aliases")]
    public void Write_MatchesTheReviewedCopy(string name)
    {
        ExpectedFile.AssertMatches(_file.Write(FileInput(name, PipelineProvider.AzureDevOps)), $"azure-devops-{name}.yml");
    }

    [Test]
    public void RelativePath_IsTheRepositoryRoot()
    {
        Assert.That(_file.RelativePath, Is.EqualTo("azure-pipelines.yml"));
        Assert.That(PipelineFiles.For(PipelineProvider.AzureDevOps), Is.InstanceOf<AzurePipelinesFile>());
    }

    [Test]
    public void Write_IsLfOnly()
    {
        Assert.That(_file.Write(FileInput("rolling-update-on-live", PipelineProvider.AzureDevOps)), Does.Not.Contain('\r'));
    }

    [Test]
    public void Write_OnlyMapsTheSecretVariable()
    {
        string file = _file.Write(FileInput("rolling-update-on-live", PipelineProvider.AzureDevOps));

        string[] keyLines = [.. file.Split('\n').Where(line => line.TrimStart().StartsWith('#') is false && line.Contains("UMBRACO_CLOUD_API_KEY:", StringComparison.Ordinal))];
        Assert.That(keyLines, Is.Not.Empty);
        Assert.That(keyLines, Has.All.EndsWith("UMBRACO_CLOUD_API_KEY: $(UMBRACO_CLOUD_API_KEY)"));
    }

    [Test]
    public void Write_EachDeployStageDependsOnBuildForTheArtifactId()
    {
        string file = _file.Write(FileInput("three-environments", PipelineProvider.AzureDevOps));

        Assert.That(file, Does.Contain("dependsOn: [Build]"));
        Assert.That(file, Does.Contain("dependsOn: [Build, Deploy_dev]"));
        Assert.That(file, Does.Contain("dependsOn: [Build, Deploy_stage]"));
    }

    [Test]
    public void Write_InstallsTheCliOutsideTheRepository()
    {
        // A global.json that pins an SDK older than 10 would otherwise run the install, which needs .NET 10
        string file = _file.Write(FileInput("global-json", PipelineProvider.AzureDevOps));

        Assert.That(file, Does.Contain(
            "            displayName: Install the Umbraco CLI\n            workingDirectory: $(Agent.TempDirectory)\n"));
    }

    [Test]
    public void Write_KeepsTheUploadResultOutOfTheRepository()
    {
        // dotnet publish runs in the repository, and would ship a JSON file written there with the site
        string file = _file.Write(FileInput("one-environment", PipelineProvider.AzureDevOps));

        Assert.That(file, Does.Contain("| tee \"$AGENT_TEMPDIRECTORY/artifact.json\""));
        Assert.That(file, Does.Contain("jq -r '.artifactId // empty' \"$AGENT_TEMPDIRECTORY/artifact.json\""));
    }

    [Test]
    public void SetupSteps_NameThePipelineSecretAndApproval()
    {
        PipelineFileInput input = FileInput("three-environments", PipelineProvider.AzureDevOps);

        Assert.That(_file.SetupSteps(input.Plan), Is.EqualTo(new[]
        {
            "Create a pipeline in Azure DevOps from azure-pipelines.yml.",
            "Add the secret variable UMBRACO_CLOUD_API_KEY to the pipeline: the CI/CD API key from the Cloud Portal.",
            "Add an approval to the Azure DevOps environment \"live\" to approve deployments to it.",
        }));
    }

    [Test]
    public void Write_BatchesCiRunsSoOneRunDeploysAtATime()
    {
        // Azure Pipelines has no concurrency key: a batched trigger waits for the running run to complete, with nothing to set up in Azure DevOps
        string file = _file.Write(FileInput("one-environment", PipelineProvider.AzureDevOps));

        Assert.That(file, Does.Contain("trigger:\n  batch: true\n  branches:\n    include:\n      - \"main\"\n"));
    }

    [Test]
    public void Write_TriggersOnTheRepositoryBranch()
    {
        string file = _file.Write(FileInput("one-environment", PipelineProvider.AzureDevOps) with { Branch = "master" });

        Assert.That(file, Does.Contain("    include:\n      - \"master\"\n"));
        Assert.That(file, Does.Not.Contain("lockBehavior"));
    }
}
