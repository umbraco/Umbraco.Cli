namespace Umbraco.Cli.Cloud;

/// <summary>
/// The options of <c>umbraco cloud deployments list</c>: the Deployments (to <see cref="Environment" />, when set) of the <see cref="Paging" /> page.
/// </summary>
internal sealed record ListCommandSettings(string? ProjectId, string? Config, string? Environment, PagingSettings Paging);
