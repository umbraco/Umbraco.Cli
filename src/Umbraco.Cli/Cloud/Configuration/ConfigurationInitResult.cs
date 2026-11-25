namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// The result of <c>umbraco cloud configuration init</c>, as written with <c>--output json</c>: the project ID and the names of the pulled values, never the CI/CD API key or the values.
/// </summary>
internal sealed record ConfigurationInitResult
{
    public required string File { get; init; }

    public required string ProjectId { get; init; }

    /// <summary>
    /// Gets <c>pulled</c>, <c>failed</c> or <c>skipped</c> (<c>--no-pull</c>): whether the configuration was pulled after saving the credentials.
    /// </summary>
    public required string Configuration { get; init; }

    /// <summary>
    /// Gets the alias of the environment the configuration was pulled from (the API's default), or <see langword="null" /> when it wasn't pulled or Umbraco Cloud doesn't say.
    /// </summary>
    public string? Environment { get; init; }

    /// <summary>
    /// Gets the names of the pulled values (empty when they weren't pulled).
    /// </summary>
    public required IReadOnlyList<string> Names { get; init; }

    /// <summary>
    /// Gets a value indicating whether the file was added to the repository's <c>.gitignore</c>.
    /// </summary>
    public required bool GitignoreUpdated { get; init; }

    public required bool InGitRepository { get; init; }
}
