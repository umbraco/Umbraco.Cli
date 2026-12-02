namespace Umbraco.Cli.Cloud.Deployments;

/// <summary>
/// The options of <c>umbraco cloud deployments status</c>: without a <see cref="DeploymentId" />, the latest deployment (to <see cref="Environment" />) is shown.
/// </summary>
internal sealed record DeploymentsStatusCommandSettings(string? ProjectId, string? DeploymentId, bool Wait, TimeSpan Timeout, string? Config = null, string? Environment = null);
