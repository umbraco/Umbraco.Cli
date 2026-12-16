using NUnit.Framework;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Pipelines;
using Umbraco.Cli.Infrastructure;
using static Umbraco.Cli.Tests.Cloud.Pipelines.PipelineFixtures;

namespace Umbraco.Cli.Tests.Cloud.Pipelines;

[TestFixture]
public class PipelinePlannerTests
{
    [Test]
    public void Plan_ThreeEnvironments_TargetsInPromotionOrder()
    {
        PipelinePlan plan = PipelinePlanner.Plan(ThreeEnvironments(), ProjectId, PipelineProvider.GitHub);

        Assert.That(plan.ProjectId, Is.EqualTo(ProjectId));
        Assert.That(plan.Targets.Select(target => target.Alias), Is.EqualTo(new[] { "dev", "stage", "live" }));
        Assert.That(plan.Targets.Select(target => target.JobId), Is.EqualTo(new[] { "deploy-dev", "deploy-stage", "deploy-live" }));
        Assert.That(plan.Targets.Select(target => target.RollingUpdate), Is.All.False);
        Assert.That(plan.FlexibleAliases, Is.Empty);
        Assert.That(plan.SkippedAliases, Is.Empty);
    }

    [Test]
    public void Plan_AzureDevOps_UsesItsJobIds()
    {
        PipelinePlan plan = PipelinePlanner.Plan(ThreeEnvironments(), ProjectId, PipelineProvider.AzureDevOps);

        Assert.That(plan.Targets.Select(target => target.JobId), Is.EqualTo(new[] { "Deploy_dev", "Deploy_stage", "Deploy_live" }));
    }

    [Test]
    public void Plan_RenamedAliases_UsesThem()
    {
        ProjectEnvironmentList environments = Artifact(
            Mainline("e1", "test", "e2"),
            Mainline("e2", "preprod", "e3"),
            Mainline("e3", "prod", null));

        PipelinePlan plan = PipelinePlanner.Plan(environments, ProjectId, PipelineProvider.GitHub);

        Assert.That(plan.Targets.Select(target => target.Alias), Is.EqualTo(new[] { "test", "preprod", "prod" }));
    }

    [Test]
    public void Plan_SlotOnMiddleEnvironment_OnlyThatOneRollingUpdate()
    {
        ProjectEnvironmentList environments = Artifact(
            Mainline("e1", "dev", "e2"),
            Mainline("e2", "stage", "e3", slot: true),
            Mainline("e3", "live", null));

        PipelinePlan plan = PipelinePlanner.Plan(environments, ProjectId, PipelineProvider.GitHub);

        Assert.That(plan.Targets.Select(target => target.RollingUpdate), Is.EqualTo(new[] { false, true, false }));
    }

    [Test]
    public void Plan_Flexible_LeftOutAndListed()
    {
        ProjectEnvironmentList environments = Artifact(
            Mainline("e1", "dev", "e2"),
            Flexible("f1", "feature"),
            Mainline("e2", "live", null));

        PipelinePlan plan = PipelinePlanner.Plan(environments, ProjectId, PipelineProvider.GitHub);

        Assert.That(plan.Targets.Select(target => target.Alias), Is.EqualTo(new[] { "dev", "live" }));
        Assert.That(plan.FlexibleAliases, Is.EqualTo(new[] { "feature" }));
    }

    [Test]
    public void Plan_NotTargetable_SkippedAndListed()
    {
        ProjectEnvironmentList environments = Artifact(
            Mainline("e1", "dev", "e2"),
            Mainline("e2", "live", null, canTarget: false));

        PipelinePlan plan = PipelinePlanner.Plan(environments, ProjectId, PipelineProvider.GitHub);

        Assert.That(plan.Targets.Select(target => target.Alias), Is.EqualTo(new[] { "dev" }));
        Assert.That(plan.SkippedAliases, Is.EqualTo(new[] { "live" }));
    }

    [Test]
    public void Plan_UnknownType_Skipped()
    {
        ProjectEnvironmentList environments = Artifact(
            Mainline("e1", "live", null),
            new ProjectEnvironment { Id = "x1", Alias = "odd", CanTarget = true });

        PipelinePlan plan = PipelinePlanner.Plan(environments, ProjectId, PipelineProvider.GitHub);

        Assert.That(plan.Targets.Select(target => target.Alias), Is.EqualTo(new[] { "live" }));
        Assert.That(plan.SkippedAliases, Is.EqualTo(new[] { "odd" }));
    }

    [Test]
    public void Plan_NoTargets_Throws()
    {
        ProjectEnvironmentList environments = Artifact(Flexible("f1", "feature"));

        CliException exception = Assert.Throws<CliException>(() => PipelinePlanner.Plan(environments, ProjectId, PipelineProvider.GitHub))!;

        Assert.That(exception.Message, Does.Contain(ProjectId));
        Assert.That(exception.ExitCode, Is.EqualTo(ExitCodes.Error));
    }

    [Test]
    public void Providers_ParseAndToOptionValue_RoundTrip()
    {
        Assert.That(PipelineProviders.Parse("github"), Is.EqualTo(PipelineProvider.GitHub));
        Assert.That(PipelineProviders.Parse("azure-devops"), Is.EqualTo(PipelineProvider.AzureDevOps));
        Assert.That(PipelineProviders.ToOptionValue(PipelineProvider.GitHub), Is.EqualTo("github"));
        Assert.That(PipelineProviders.ToOptionValue(PipelineProvider.AzureDevOps), Is.EqualTo("azure-devops"));
    }

    [Test]
    public void Providers_Label_NamesTheCiSystem()
    {
        Assert.That(PipelineProviders.Label(PipelineProvider.GitHub), Is.EqualTo("GitHub Actions"));
        Assert.That(PipelineProviders.Label(PipelineProvider.AzureDevOps), Is.EqualTo("Azure Pipelines"));
    }

    [Test]
    public void Providers_ParseUnknown_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PipelineProviders.Parse("gitlab"));
    }
}
