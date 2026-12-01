namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// The result of <c>umbraco cloud configuration pull</c>, as written with <c>--output json</c>: the names of the values, never the values themselves.
/// </summary>
internal sealed record ConfigurationPullResult
{
    /// <summary>
    /// Gets the full path of the web project's project file.
    /// </summary>
    public required string Project { get; init; }

    /// <summary>
    /// Gets the project's <c>UserSecretsId</c>, as written in the project file.
    /// </summary>
    public required string UserSecretsId { get; init; }

    /// <summary>
    /// Gets the full path of the user secrets file (<c>secrets.json</c>) the values were written to.
    /// </summary>
    public required string SecretsFile { get; init; }

    /// <summary>
    /// Gets the alias of the environment the configuration was pulled from, or <see langword="null" /> when Umbraco Cloud doesn't say.
    /// </summary>
    public string? Environment { get; init; }

    /// <summary>
    /// Gets the configuration keys of the pulled values.
    /// </summary>
    public required IReadOnlyList<string> Names { get; init; }

    /// <summary>
    /// Gets the configuration keys of the previous pull that were removed from the user secrets, as Umbraco Cloud no longer has them.
    /// </summary>
    public required IReadOnlyList<string> Removed { get; init; }
}
