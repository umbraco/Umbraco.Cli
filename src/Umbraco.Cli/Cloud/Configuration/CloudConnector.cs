using System.Net;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// The project ID and CI/CD API key of an Umbraco Cloud project that were resolved (and, when the command was interactive, checked with Umbraco Cloud).
/// </summary>
/// <param name="ProjectId">The project ID, normalized.</param>
/// <param name="ApiKey">The CI/CD API key, trimmed; <c>null</c> when there's none.</param>
/// <param name="SaveApiKey">Whether the key may be saved in the CLI's credentials file: it was typed or already saved, not read from the environment variable.</param>
internal sealed record CloudConnection(string ProjectId, string? ApiKey, bool SaveApiKey)
{
    /// <summary>
    /// Describes the connection without the API key, which is never printed, not even in debug output.
    /// </summary>
    public override string ToString() => $"{nameof(CloudConnection)} {{ {nameof(ProjectId)} = {ProjectId}, {nameof(SaveApiKey)} = {SaveApiKey} }}";
}

/// <summary>
/// Resolves the Umbraco Cloud project ID and CI/CD API key for <c>umbraco new</c>: from the option and the environment variables, and in an interactive run
/// also from the credentials file or by asking, then checking them with Umbraco Cloud. A failure only warns, the project is created without the connection.
/// </summary>
internal sealed class CloudConnector(ICloudApiClient cloudApiClient, IPrompter prompter, IEnvironment environment, IReporter reporter)
{
    /// <summary>
    /// The question for the project ID, which can be left empty.
    /// </summary>
    public const string ProjectIdQuestion = "Umbraco Cloud project ID (leave empty to set it up later):";

    /// <summary>
    /// The question for the project ID when it's asked again after Umbraco Cloud rejected it, with the previous answer as the default.
    /// </summary>
    public const string ProjectIdRetryQuestion = "Umbraco Cloud project ID:";

    /// <summary>
    /// The question for the CI/CD API key.
    /// </summary>
    public const string ApiKeyQuestion = "CI/CD API key:";

    /// <summary>
    /// The question for the CI/CD API key in <c>umbraco new</c>, which can be left empty.
    /// </summary>
    public const string ApiKeyOptionalQuestion = "CI/CD API key (leave empty to set it up later):";

    /// <summary>
    /// The number of times the project ID and key are checked with Umbraco Cloud before giving up.
    /// </summary>
    public const int MaxChecks = 3;

    private const string ContinueWithoutConnecting = "hint: Continuing without connecting to Umbraco Cloud; run 'umbraco cloud configuration connect' later.";

    /// <summary>
    /// Resolves the project ID and key, and in an interactive run asks for what's missing and checks them with Umbraco Cloud (up to <see cref="MaxChecks" /> times).
    /// </summary>
    /// <param name="projectIdOption">The project ID option, already normalized.</param>
    /// <param name="interactive">Whether prompting (and with it checking with Umbraco Cloud) is allowed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The connection, or <c>null</c> when there's no project ID, or the interactive check failed (a warning says why).</returns>
    public async Task<CloudConnection?> ConnectAsync(string? projectIdOption, bool interactive, CancellationToken cancellationToken)
    {
        bool typedProjectId = false;
        string? projectId = projectIdOption;
        if (string.IsNullOrWhiteSpace(projectId) is false)
        {
            projectId = projectId.Trim();
        }
        else if (GetVariable(CloudCredentialsResolver.ProjectIdVariable) is { } variable)
        {
            try
            {
                projectId = ProjectIds.Normalize(variable);
            }
            catch (UsageException exception)
            {
                reporter.Warning($"{CloudCredentialsResolver.ProjectIdVariable}: {exception.Message} The UserSecretsId wasn't set and the configuration wasn't pulled.", exception.Hint);
                return null;
            }
        }
        else if (interactive)
        {
            projectId = await AskProjectIdAsync(cancellationToken);
            typedProjectId = true;
        }
        else
        {
            projectId = null;
        }

        if (projectId is null)
        {
            return null;
        }

        string? environmentKey = GetVariable(CloudCredentialsResolver.ApiKeyVariable)?.Trim();
        if (interactive is false)
        {
            return new CloudConnection(projectId, environmentKey, SaveApiKey: false);
        }

        string? apiKey = environmentKey;
        if (apiKey is null)
        {
            try
            {
                apiKey = ReadSavedKey(projectId);
            }
            catch (CliException exception)
            {
                // Saving a typed key would fail on the same file, so the project isn't connected (the message names the file, never its content)
                reporter.Warning(
                    $"{exception.Message} The UserSecretsId wasn't set and the configuration wasn't pulled.",
                    "Fix or delete the file, then run 'umbraco cloud configuration connect'.");
                return null;
            }
        }

        if (apiKey is null)
        {
            apiKey = await AskApiKeyAsync(cancellationToken);
            if (apiKey is null)
            {
                reporter.Info(ContinueWithoutConnecting);
                return null;
            }
        }

        bool fromEnvironment = environmentKey is not null;
        for (int check = 1; ; check++)
        {
            try
            {
                reporter.Info("Checking the project ID and CI/CD API key with Umbraco Cloud.");
                await cloudApiClient.GetLatestDeploymentIdAsync(new CloudCredentials(projectId, apiKey), environmentAlias: null, includeActive: false, cancellationToken);
                return new CloudConnection(projectId, apiKey, SaveApiKey: fromEnvironment is false);
            }
            catch (CloudApiException exception) when (exception.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                // The key is asked again unless it came from the environment variable or the checks are used up
                bool retry = fromEnvironment is false && check < MaxChecks;
                reporter.Warning("The Umbraco Cloud project ID or CI/CD API key wasn't accepted.", retry ? null : exception.Hint);
                if (retry is false)
                {
                    reporter.Info(ContinueWithoutConnecting);
                    return null;
                }
            }
            catch (Exception exception) when (NetworkRetry.IsNetworkFailure(exception, cancellationToken))
            {
                // Umbraco Cloud couldn't be reached, which says nothing about the ID and key: they're checked again if asked to, without using up a check
                if (await NetworkRetry.AskAsync(exception, prompter, reporter, cancellationToken))
                {
                    check--;
                    continue;
                }

                reporter.Info(ContinueWithoutConnecting);
                return null;
            }
            catch (Exception exception) when (exception is not OperationCanceledException || cancellationToken.IsCancellationRequested is false)
            {
                // Whatever fails (also an unparsable response), the project is created without the connection; the messages never quote the key
                reporter.Warning($"The project ID and CI/CD API key couldn't be checked with Umbraco Cloud: {exception.Message}", (exception as CliException)?.Hint);
                reporter.Info(ContinueWithoutConnecting);
                return null;
            }

            if (typedProjectId)
            {
                projectId = await AskProjectIdAgainAsync(projectId, cancellationToken);
            }

            apiKey = await AskApiKeyAsync(cancellationToken);
            if (apiKey is null)
            {
                reporter.Info(ContinueWithoutConnecting);
                return null;
            }
        }
    }

    /// <summary>
    /// Asks for the project ID until it's a project ID or empty (<c>null</c>).
    /// </summary>
    private async Task<string?> AskProjectIdAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            string answer = await prompter.AskOptionalAsync(ProjectIdQuestion, cancellationToken);
            if (string.IsNullOrWhiteSpace(answer))
            {
                return null;
            }

            try
            {
                return ProjectIds.Normalize(answer);
            }
            catch (UsageException exception)
            {
                reporter.Warning(exception.Message, exception.Hint);
            }
        }
    }

    /// <summary>
    /// Asks for the project ID again, with the previous one as the default, until it's a project ID.
    /// </summary>
    private async Task<string> AskProjectIdAgainAsync(string previous, CancellationToken cancellationToken)
    {
        while (true)
        {
            string answer = await prompter.AskAsync(ProjectIdRetryQuestion, previous, cancellationToken);
            try
            {
                return ProjectIds.Normalize(answer);
            }
            catch (UsageException exception)
            {
                reporter.Warning(exception.Message, exception.Hint);
                previous = answer;
            }
        }
    }

    /// <summary>
    /// Asks for the CI/CD API key, which can be left empty (<c>null</c>: the project isn't connected).
    /// </summary>
    private async Task<string?> AskApiKeyAsync(CancellationToken cancellationToken)
    {
        string answer = await prompter.AskOptionalSecretAsync(ApiKeyOptionalQuestion, cancellationToken);
        return string.IsNullOrWhiteSpace(answer) ? null : answer.Trim();
    }

    /// <summary>
    /// Reads the key saved in the CLI's credentials file; <c>null</c> when there's none.
    /// </summary>
    /// <exception cref="CliException">The file can't be read (the message names the file, never its content).</exception>
    private string? ReadSavedKey(string projectId)
        => new CloudCredentialsStore(environment.DataDirectory).Read(projectId)?.ApiKey is { } saved && string.IsNullOrWhiteSpace(saved) is false ? saved.Trim() : null;

    /// <summary>
    /// Gets an environment variable; <c>null</c> when it's not set or blank.
    /// </summary>
    private string? GetVariable(string name) => environment.GetVariable(name) is { } value && string.IsNullOrWhiteSpace(value) is false ? value : null;
}
