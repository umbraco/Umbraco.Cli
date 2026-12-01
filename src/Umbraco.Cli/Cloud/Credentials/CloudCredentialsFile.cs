namespace Umbraco.Cli.Cloud.Credentials;

/// <summary>
/// What the CLI stores for one Umbraco Cloud project in its own data directory: the CI/CD API key and the names of the configuration keys it pulled.
/// </summary>
internal sealed record CloudCredentialsFile
{
    /// <summary>
    /// Gets the Umbraco Cloud project ID.
    /// </summary>
    public required string ProjectId { get; init; }

    /// <summary>
    /// Gets the project's CI/CD API key, if it has been stored.
    /// </summary>
    public string? ApiKey { get; init; }

    /// <summary>
    /// Gets the names of the configuration keys pulled from Umbraco Cloud (never their values).
    /// </summary>
    public IReadOnlyList<string> PulledKeys { get; init; } = [];
}
