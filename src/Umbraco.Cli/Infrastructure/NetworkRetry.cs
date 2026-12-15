using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Infrastructure;

/// <summary>
/// Offers to try a network call again when it failed in an interactive run, so the answers already given aren't lost.
/// </summary>
internal static class NetworkRetry
{
    /// <summary>
    /// The question asked after a network failure.
    /// </summary>
    public const string Question = "Try again? The answers you've given are kept.";

    /// <summary>
    /// Gets whether an exception is a network failure: no connection, or no response in time (not a cancellation by the user). The clients wrap these in a
    /// <see cref="CliException" /> after their own retries, with the network failure as its inner exception.
    /// </summary>
    public static bool IsNetworkFailure(Exception exception, CancellationToken cancellationToken)
    {
        static bool IsTimeout(Exception exception, CancellationToken cancellationToken) => exception is OperationCanceledException && cancellationToken.IsCancellationRequested is false;

        return exception is HttpRequestException
            || IsTimeout(exception, cancellationToken)
            || (exception is CliException && (exception.InnerException is HttpRequestException || (exception.InnerException is not null && IsTimeout(exception.InnerException, cancellationToken))));
    }

    /// <summary>
    /// Reports a network failure and asks whether to try again.
    /// </summary>
    /// <returns>Whether to try again.</returns>
    public static async Task<bool> AskAsync(Exception exception, IPrompter prompter, IReporter reporter, CancellationToken cancellationToken)
    {
        reporter.Warning(exception.Message, "Check your internet connection.");
        return await prompter.ConfirmAsync(Question, defaultValue: true, cancellationToken);
    }

    /// <summary>
    /// Runs a network call; in an interactive run, a network failure asks whether to try again, and is thrown when the answer is no.
    /// </summary>
    public static async Task<T> RunAsync<T>(Func<Task<T>> call, bool interactive, IPrompter prompter, IReporter reporter, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                return await call();
            }
            catch (Exception exception) when (interactive && IsNetworkFailure(exception, cancellationToken))
            {
                if (await AskAsync(exception, prompter, reporter, cancellationToken) is false)
                {
                    throw;
                }
            }
        }
    }
}
