namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// The options of <c>umbraco cloud pipelines create</c>.
/// </summary>
/// <param name="ProjectId">The Umbraco Cloud project ID (<c>--project-id</c>).</param>
/// <param name="Provider">The <c>--provider</c> value, or <see langword="null" /> to ask for it.</param>
/// <param name="Project">The web project to publish (<c>--project</c>), or <see langword="null" /> for the one found from the current directory.</param>
/// <param name="Force">Overwrite the pipeline file when it exists.</param>
/// <param name="DryRun">Write the pipeline to stdout instead of to its file.</param>
/// <param name="NonInteractive">Never prompt.</param>
internal sealed record PipelinesCreateCommandSettings(string? ProjectId, string? Provider, string? Project, bool Force, bool DryRun, bool NonInteractive);
