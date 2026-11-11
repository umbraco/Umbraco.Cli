namespace Umbraco.Cli.Cloud.Secrets;

/// <summary>
/// The result of <c>umbraco cloud secrets init</c>, as written with <c>--output json</c>: the project ID and the names of the pulled values, never the CI/CD API key or the values.
/// </summary>
internal sealed record SecretsInitResult
{
    public required string File { get; init; }

    public required string ProjectId { get; init; }

    /// <summary>
    /// Gets the overridden API URL (<c>UMBRACO_CLOUD_API_URL</c>) that was saved, or <c>null</c> for the default.
    /// </summary>
    public string? ApiUrl { get; init; }

    /// <summary>
    /// Gets <c>pulled</c>, <c>failed</c> or <c>skipped</c> (<c>--no-pull</c>): whether the local development values were pulled after saving the credentials.
    /// </summary>
    public required string Secrets { get; init; }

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
