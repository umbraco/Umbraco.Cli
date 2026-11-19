namespace Umbraco.Cli.Cloud;

/// <summary>
/// The options of <c>umbraco cloud deployments artifacts</c>.
/// </summary>
internal sealed record ArtifactsCommandSettings(string? ProjectId, string? Config, PagingSettings Paging);
