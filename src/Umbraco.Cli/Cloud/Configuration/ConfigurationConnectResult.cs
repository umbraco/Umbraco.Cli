namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// The result of <c>umbraco cloud configuration connect</c>, as written with <c>--output json</c>: the project ID, where things were written and the names of the
/// pulled values, never the CI/CD API key or the values.
/// </summary>
internal sealed record ConfigurationConnectResult
{
    /// <summary>
    /// Gets the full path of the web project's project file.
    /// </summary>
    public required string Project { get; init; }

    public required string ProjectId { get; init; }

    /// <summary>
    /// Gets the project's <c>UserSecretsId</c>, as written in the project file.
    /// </summary>
    public required string UserSecretsId { get; init; }

    /// <summary>
    /// Gets the full path of the project's user secrets file (<c>secrets.json</c>).
    /// </summary>
    public required string SecretsFile { get; init; }

    /// <summary>
    /// Gets the full path of the CLI's credentials file the CI/CD API key was saved in.
    /// </summary>
    public required string CredentialsFile { get; init; }

    /// <summary>
    /// Gets a value indicating whether the <c>UserSecretsId</c> was added to the project file or replaced in it (the change should be committed).
    /// </summary>
    public required bool CsprojUpdated { get; init; }

    /// <summary>
    /// Gets the number of the developer's own values copied from the user secrets of the <c>UserSecretsId</c> that was replaced.
    /// </summary>
    public required int CopiedValues { get; init; }

    /// <summary>
    /// Gets <c>pulled</c>, <c>failed</c> or <c>skipped</c> (<c>--no-pull</c>): whether the configuration was pulled after saving the credentials.
    /// </summary>
    public required string Configuration { get; init; }

    /// <summary>
    /// Gets the alias of the environment the configuration was pulled from (the API's default), or <see langword="null" /> when it wasn't pulled or Umbraco Cloud doesn't say.
    /// </summary>
    public string? Environment { get; init; }

    /// <summary>
    /// Gets the configuration keys of the pulled values (empty when they weren't pulled).
    /// </summary>
    public required IReadOnlyList<string> Names { get; init; }

    /// <summary>
    /// Gets the configuration keys of the previous pull that were removed from the user secrets, as Umbraco Cloud no longer has them (empty when the configuration wasn't pulled).
    /// </summary>
    public required IReadOnlyList<string> Removed { get; init; }
}
