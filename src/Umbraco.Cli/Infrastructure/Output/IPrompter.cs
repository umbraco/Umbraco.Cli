namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// Asks the user for input (only used when stdin and stderr are interactive).
/// </summary>
internal interface IPrompter
{
    Task<string> SelectAsync(string title, IReadOnlyList<string> choices, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> SelectManyAsync(string title, IReadOnlyList<string> choices, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for a value; with an empty <paramref name="defaultValue" />, an answer is required.
    /// </summary>
    Task<string> AskAsync(string question, string defaultValue, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for a value that may be left empty.
    /// </summary>
    Task<string> AskOptionalAsync(string question, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for a secret without echoing it.
    /// </summary>
    Task<string> AskSecretAsync(string question, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for a secret without echoing it; it may be left empty.
    /// </summary>
    Task<string> AskOptionalSecretAsync(string question, CancellationToken cancellationToken);

    /// <summary>
    /// Asks a yes/no question; an empty answer is <paramref name="defaultValue" />.
    /// </summary>
    Task<bool> ConfirmAsync(string question, bool defaultValue, CancellationToken cancellationToken);
}
