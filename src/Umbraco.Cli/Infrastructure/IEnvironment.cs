namespace Umbraco.Cli.Infrastructure;

/// <summary>
/// The process environment, abstracted so commands can be tested without touching the real console or environment variables.
/// </summary>
internal interface IEnvironment
{
    string CurrentDirectory { get; }

    /// <summary>
    /// Gets the directory the CLI caches data in (such as template stores).
    /// </summary>
    string CacheDirectory { get; }

    /// <summary>
    /// Gets the directory the CLI keeps its own data in (such as the credentials pulled from Umbraco Cloud), which isn't a cache and isn't inside any repository.
    /// </summary>
    string DataDirectory { get; }

    bool IsInputRedirected { get; }

    bool IsErrorRedirected { get; }

    string? GetVariable(string name);
}
