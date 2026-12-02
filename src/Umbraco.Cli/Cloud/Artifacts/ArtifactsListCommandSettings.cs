namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// The options of <c>umbraco cloud artifacts list</c>.
/// </summary>
internal sealed record ArtifactsListCommandSettings(string? ProjectId, string? Config, PagingSettings Paging);
