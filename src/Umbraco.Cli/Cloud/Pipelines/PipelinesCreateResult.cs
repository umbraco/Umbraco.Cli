namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// The result of <c>umbraco cloud pipelines create</c>, as written with <c>--output json</c>.
/// </summary>
/// <param name="Path">The pipeline file, relative to the repository root.</param>
/// <param name="Provider">The <c>--provider</c> value: <c>github</c> or <c>azure-devops</c>.</param>
/// <param name="ProjectId">The Umbraco Cloud project the pipeline deploys to.</param>
/// <param name="ProjectPath">The web project it publishes, relative to the repository root.</param>
/// <param name="Branch">The branch whose pushes run it.</param>
/// <param name="Environments">The Environments it deploys to, in order.</param>
/// <param name="FlexibleEnvironments">The flexible Environments it doesn't deploy to.</param>
/// <param name="SkippedEnvironments">The other Environments it doesn't deploy to.</param>
/// <param name="SetupSteps">What to set up in the CI system before the first run.</param>
/// <param name="Content">The pipeline, with <c>--dry-run</c> only.</param>
internal sealed record PipelinesCreateResult(
    string Path,
    string Provider,
    string ProjectId,
    string ProjectPath,
    string Branch,
    IReadOnlyList<PipelineEnvironmentResult> Environments,
    IReadOnlyList<string> FlexibleEnvironments,
    IReadOnlyList<string> SkippedEnvironments,
    IReadOnlyList<string> SetupSteps,
    string? Content);

/// <summary>
/// An Environment a generated pipeline deploys to.
/// </summary>
/// <param name="Alias">The Environment's alias.</param>
/// <param name="RollingUpdate">Whether the pipeline deploys to its deployment slot, then swaps or rejects it.</param>
internal sealed record PipelineEnvironmentResult(string Alias, bool RollingUpdate);
