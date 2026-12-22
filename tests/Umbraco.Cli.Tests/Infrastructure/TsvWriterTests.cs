using NUnit.Framework;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
public class TsvWriterTests
{
    private const string EnvironmentHeader = "id\talias\tdisplayName\ttype\tnextEnvironmentId\tcanTarget\n";
    private const string ArtifactHeader = "artifactId\tfileName\tblobUrl\tfileSize\tcreatedUtc\tdescription\tversion\tdetectedDeploymentType\n";

    private static readonly DateTimeOffset Created = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public void ListResult_WritesAHeaderAndOneRowPerItem_SkippingNestedValues()
    {
        var list = new ProjectEnvironmentList
        {
            ProjectId = "p-1",
            DeploymentType = "Artifact",
            Environments =
            [
                new ProjectEnvironment
                {
                    Id = "e1", Alias = "dev", DisplayName = "Development", Type = "Mainline", NextEnvironmentId = "e2", CanTarget = true,
                    LastCicdDeployment = new LastCicdDeployment { DeploymentId = "d-1", ArtifactId = "a-1", CompletedUtc = Created },
                },
                new ProjectEnvironment
                {
                    Id = "e3", Alias = "live", DisplayName = "Live", Type = "Mainline", CanTarget = false,
                    DeploymentSlot = new DeploymentSlot { SlotName = "warmup" },
                },
            ],
        };

        string tsv = TsvWriter.Write(list, CliJsonContext.Default.ProjectEnvironmentList);

        Assert.That(tsv, Is.EqualTo(EnvironmentHeader + "e1\tdev\tDevelopment\tMainline\te2\ttrue\ne3\tlive\tLive\tMainline\t\tfalse\n"));
    }

    [Test]
    public void ListResult_MissingValue_IsAnEmptyField()
    {
        var list = new ProjectEnvironmentList { Environments = [new ProjectEnvironment { Alias = "dev" }, new ProjectEnvironment { Id = "e1", Alias = "live", Type = "Mainline" }] };

        string[] rows = TsvWriter.Write(list, CliJsonContext.Default.ProjectEnvironmentList).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.That(rows.Select(row => row.Count(character => character == '\t')), Is.EqualTo(new[] { 5, 5, 5 }));
        Assert.That(rows[1], Is.EqualTo("\tdev\t\t\t\tfalse"));
    }

    [Test]
    public void ListResult_Empty_WritesOnlyTheHeader()
        => Assert.That(TsvWriter.Write(new ProjectEnvironmentList(), CliJsonContext.Default.ProjectEnvironmentList), Is.EqualTo(EnvironmentHeader));

    [Test]
    public void DeploymentPage_IsAList()
    {
        var page = new DeploymentPage
        {
            ProjectId = "p-1",
            TotalItems = 2,
            TakenItems = 2,
            Deployments =
            [
                new DeploymentSummary { DeploymentId = "d-2", ArtifactId = "a-2", EnvironmentAlias = "live", DeploymentState = "Completed", CreatedUtc = Created },
                new DeploymentSummary { DeploymentId = "d-1", DeploymentState = "Failed", CloudRepositoryUpdated = false },
            ],
        };

        string tsv = TsvWriter.Write(page, CliJsonContext.Default.DeploymentPage);

        Assert.That(tsv, Is.EqualTo("deploymentId\tartifactId\tenvironmentAlias\tdeploymentState\tcreatedUtc\tcompletedUtc\tmodifiedUtc\tcloudRepositoryUpdated\n" + "d-2\ta-2\tlive\tCompleted\t2026-12-21T10:00:00+00:00\t\t\t\nd-1\t\t\tFailed\t\t\t\tfalse\n"));
    }

    [Test]
    public void ArtifactPage_IsAList()
    {
        var page = new ArtifactPage { Artifacts = [new ArtifactResponse { ArtifactId = "a-1", FileName = "site.zip", FileSize = 1024, CreatedUtc = Created, Version = "1.0.0" }] };

        string tsv = TsvWriter.Write(page, CliJsonContext.Default.ArtifactPage);

        Assert.That(tsv, Is.EqualTo(ArtifactHeader + "a-1\tsite.zip\t\t1024\t2026-12-21T10:00:00+00:00\t\t1.0.0\t\n"));
    }

    [Test]
    public void SingleResult_IsAHeaderAndOneRow_SkippingArraysAndIgnoredProperties()
    {
        var deployment = new DeploymentResponse
        {
            ArtifactId = "a-1",
            DeploymentId = "d-1",
            DeploymentState = "Completed",
            CreatedUtc = Created,
            DeploymentStatusMessages = [new DeploymentStatusMessage { Message = "Done", TimestampUtc = Created }],
        };

        string tsv = TsvWriter.Write(deployment, CliJsonContext.Default.DeploymentResponse);

        Assert.That(tsv, Is.EqualTo("artifactId\tdeploymentId\tprojectId\tenvironmentAlias\tdeploymentState\tcreatedUtc\tcompletedUtc\tmodifiedUtc\tcloudRepositoryUpdated\tswapRequested\tcommitMessage\tslotUrl\tswapExpiresUtc\tfailureReason\n" + "a-1\td-1\t\t\tCompleted\t2026-12-21T10:00:00+00:00\t\t\t\tfalse\t\t\t\t\n"));
    }

    [Test]
    public void Value_WithTabsAndLineBreaks_StaysInOneField()
    {
        var artifact = new ArtifactResponse { ArtifactId = "a-1", Description = "x\ty\r\nz" };

        string tsv = TsvWriter.Write(artifact, CliJsonContext.Default.ArtifactResponse);

        Assert.That(tsv, Is.EqualTo(ArtifactHeader + "a-1\t\t\t0\t\tx y  z\t\t\n"));
    }

    [TestCase(0x1B)]
    [TestCase(0x07)]
    [TestCase(0x00)]
    [TestCase(0x0B)]
    [TestCase(0x0C)]
    [TestCase(0x7F)]
    [TestCase(0x85)]
    [TestCase(0x9B)]
    [TestCase(0x2028)]
    [TestCase(0x2029)]
    public void Value_WithOtherControlCharactersOrLineSeparators_HasSpacesInstead(int character)
    {
        var artifact = new ArtifactResponse { ArtifactId = "a-1", Description = $"x{(char)character}y" };

        string tsv = TsvWriter.Write(artifact, CliJsonContext.Default.ArtifactResponse);

        Assert.That(tsv, Is.EqualTo(ArtifactHeader + "a-1\t\t\t0\t\tx y\t\t\n"));
    }
}
