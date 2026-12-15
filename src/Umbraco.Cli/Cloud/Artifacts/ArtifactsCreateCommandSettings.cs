namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// The options of <c>umbraco cloud artifacts create</c>.
/// </summary>
/// <param name="ProjectId">The <c>--project-id</c> option.</param>
/// <param name="Source">What to upload.</param>
/// <param name="CommandLine">The command line as parsed (the command and its options, without the tool name), which the hint for a missing source repeats.</param>
internal sealed record ArtifactsCreateCommandSettings(string? ProjectId, ArtifactSource Source, IReadOnlyList<string> CommandLine);
