using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// Decides what a generated pipeline deploys to, from a project's Environments: every mainline Environment a deployment can target, in promotion order, with a rolling update
/// where the Environment has a deployment slot.
/// </summary>
internal static class PipelinePlanner
{
    /// <exception cref="CliException">No Environment can be deployed to.</exception>
    public static PipelinePlan Plan(ProjectEnvironmentList environments, string projectId, PipelineProvider provider)
    {
        IReadOnlyList<ProjectEnvironment> sorted = EnvironmentOrder.Sort(environments.Environments);
        List<ProjectEnvironment> targets = [.. sorted.Where(environment => environment.Type == EnvironmentTypes.Mainline && environment.CanTarget)];
        List<string> flexible = [.. sorted.Where(environment => environment.Type == EnvironmentTypes.Flexible).Select(environment => environment.Alias)];
        List<string> skipped = [.. sorted.Where(environment => environment.Type != EnvironmentTypes.Flexible && targets.Contains(environment) is false).Select(environment => environment.Alias)];

        if (targets.Count == 0)
        {
            throw new CliException($"Umbraco Cloud project {projectId} has no environment the pipeline can deploy to.");
        }

        IReadOnlyList<string> jobIds = PipelineJobIds.Create([.. targets.Select(environment => environment.Alias)], provider);
        return new PipelinePlan(
            projectId,
            [.. targets.Select((environment, index) => new PipelineTarget(environment.Alias, jobIds[index], environment.DeploymentSlot is not null))],
            flexible,
            skipped);
    }
}
