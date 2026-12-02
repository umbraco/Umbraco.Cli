namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// The options of <c>umbraco cloud deployments artifacts</c>.
/// </summary>
internal sealed record ArtifactsListCommandSettings(string? ProjectId, string? Config, PagingSettings Paging);
