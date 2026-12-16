using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Pipelines;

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

    /// <summary>
    /// The input of each case a provider's generated file is compared for (<c>one-environment</c>, <c>three-environments</c>, <c>rolling-update-on-live</c>, <c>global-json</c>
    /// and <c>hyphenated-aliases</c>), with the <c>Expected</c> copy named <c>{provider}-{name}.yml</c>.
    /// </summary>
    public static PipelineFileInput FileInput(string name, PipelineProvider provider)
    {
        ProjectEnvironmentList environments = name switch
        {
            "one-environment" => Artifact(Mainline("e1", "live", null)),
            "three-environments" => Artifact([.. ThreeEnvironments().Environments, Flexible("f1", "feature"), Mainline("e9", "old", null, canTarget: false)]),
            "rolling-update-on-live" => ThreeEnvironments(slotOnLive: true),
            "global-json" => ThreeEnvironments(),
            "hyphenated-aliases" => Artifact(Mainline("e1", "test-1", "e2"), Mainline("e2", "pre-prod", "e3"), Mainline("e3", "live", null, slot: true)),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

        return new PipelineFileInput(
            PipelinePlanner.Plan(environments, ProjectId, provider),
            "src/MySite/MySite.csproj",
            "main",
            new DotnetSdk(UseGlobalJson: name == "global-json", "10.0.x"),
            "1.2.3",
            new DateOnly(2026, 12, 15));
    }
}
