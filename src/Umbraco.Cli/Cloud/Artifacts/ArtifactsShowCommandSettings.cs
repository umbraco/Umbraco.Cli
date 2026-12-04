namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// The options of <c>umbraco cloud artifacts show</c>.
/// </summary>
internal sealed record ArtifactsShowCommandSettings(string? ProjectId, string? Config, string ArtifactId);
