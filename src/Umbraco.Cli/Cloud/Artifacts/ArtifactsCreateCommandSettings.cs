using Umbraco.Cli.Cloud.Artifacts;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// The options of <c>umbraco cloud deployments upload</c>.
/// </summary>
internal sealed record ArtifactsCreateCommandSettings(string? ProjectId, ArtifactSource Source, string? Config = null);
