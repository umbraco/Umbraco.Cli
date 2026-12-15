using Umbraco.Cli.Cloud.Api;

namespace Umbraco.Cli.Tests.Cloud.Pipelines;

/// <summary>
/// Environments of an Umbraco Cloud project, for the tests of <c>umbraco cloud pipelines create</c>.
/// </summary>
internal static class PipelineFixtures
{
    public const string ProjectId = "a1b2c3d4-0000-0000-0000-000000000000";

    public static ProjectEnvironment Mainline(string id, string alias, string? nextId, bool slot = false, bool canTarget = true) => new()
    {
        Id = id,
        Alias = alias,
        DisplayName = alias.ToUpperInvariant(),
        Type = EnvironmentTypes.Mainline,
        NextEnvironmentId = nextId,
        CanTarget = canTarget,
        DeploymentSlot = slot ? new DeploymentSlot { SlotName = "warmup" } : null,
    };

    public static ProjectEnvironment Flexible(string id, string alias) => new()
    {
        Id = id,
        Alias = alias,
        Type = EnvironmentTypes.Flexible,
        CanTarget = true,
    };

    public static ProjectEnvironmentList Artifact(params ProjectEnvironment[] environments) => new()
    {
        ProjectId = ProjectId,
        DeploymentType = DeploymentTypes.Artifact,
        Environments = environments,
    };

    /// <summary>
    /// <c>dev</c> → <c>stage</c> → <c>live</c>, given in API order <c>live</c>, <c>dev</c>, <c>stage</c>.
    /// </summary>
    public static ProjectEnvironmentList ThreeEnvironments(bool slotOnLive = false) => Artifact(
        Mainline("e3", "live", null, slot: slotOnLive),
        Mainline("e1", "dev", "e2"),
        Mainline("e2", "stage", "e3"));
}
