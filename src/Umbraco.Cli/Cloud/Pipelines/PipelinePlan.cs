namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// What a generated pipeline deploys: the project, and its Environments in the order the pipeline deploys to them.
/// </summary>
/// <param name="ProjectId">The Umbraco Cloud project ID.</param>
/// <param name="Targets">The mainline Environments the pipeline deploys to, in promotion order.</param>
/// <param name="FlexibleAliases">The flexible Environments, which the pipeline doesn't deploy to.</param>
/// <param name="SkippedAliases">The other Environments it doesn't deploy to: mainline ones a deployment can't target, and ones of an unknown type.</param>
internal sealed record PipelinePlan(string ProjectId, IReadOnlyList<PipelineTarget> Targets, IReadOnlyList<string> FlexibleAliases, IReadOnlyList<string> SkippedAliases);

/// <summary>
/// An Environment the pipeline deploys to.
/// </summary>
/// <param name="Alias">The Environment's alias: what <c>--environment</c> takes, the name of the CI environment, and the name the pipeline shows.</param>
/// <param name="JobId">The alias made into a job (GitHub) or stage (Azure DevOps) ID, unique in the pipeline.</param>
/// <param name="RollingUpdate">Whether the Environment has a deployment slot, so the pipeline deploys to the slot, then swaps or rejects it.</param>
internal sealed record PipelineTarget(string Alias, string JobId, bool RollingUpdate);
