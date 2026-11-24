namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// The configuration of a project for local development against one of its environments, from <c>GET /v2/projects/{projectId}/configuration</c>
/// (mapped from the generated model, see <see cref="CloudApiMapping" />).
/// </summary>
/// <param name="EnvironmentAlias">The alias of the environment the configuration is for (the API's default when none was asked for), or <see langword="null" /> when Umbraco Cloud doesn't say.</param>
/// <param name="Variables">The environment variables to set, by name. The values include secrets: never print them.</param>
internal sealed record ProjectConfiguration(string? EnvironmentAlias, IReadOnlyDictionary<string, string> Variables);
