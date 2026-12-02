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
internal sealed record CloudConnection(string ProjectId, string? ApiKey, bool SaveApiKey);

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
    /// The number of times the project ID and key are checked with Umbraco Cloud before giving up.
    /// </summary>
    public const int MaxChecks = 3;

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
                    "Fix or delete the file, then run 'umbraco cloud configuration init' in the project's directory.");
                return null;
            }
        }

        if (apiKey is null)
        {
            apiKey = await AskApiKeyAsync(cancellationToken);
            if (apiKey is null)
            {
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
                reporter.Warning("The Umbraco Cloud project ID or CI/CD API key wasn't accepted.", exception.Hint);
                if (fromEnvironment || check >= MaxChecks)
                {
                    return null;
                }
            }
            catch (Exception exception) when (exception is CliException or HttpRequestException)
            {
                // The messages never quote the key
                reporter.Warning($"The project ID and CI/CD API key couldn't be checked with Umbraco Cloud: {exception.Message}", (exception as CliException)?.Hint);
                return null;
            }

            if (typedProjectId)
            {
                projectId = await AskProjectIdAgainAsync(projectId, cancellationToken);
            }

            apiKey = await AskApiKeyAsync(cancellationToken);
            if (apiKey is null)
            {
                return null;
            }

            fromEnvironment = false;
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

    private async Task<string?> AskApiKeyAsync(CancellationToken cancellationToken)
    {
        string answer = await prompter.AskSecretAsync(ApiKeyQuestion, cancellationToken);
        if (string.IsNullOrWhiteSpace(answer))
        {
            reporter.Warning("No CI/CD API key was entered.");
            return null;
        }

        return answer.Trim();
    }

    /// <summary>
    /// Reads the key saved in the CLI's credentials file; <c>null</c> when there's none.
    /// </summary>
    /// <exception cref="CliException">The file can't be read (the message names the file, never its content).</exception>
    private string? ReadSavedKey(string projectId)
        => new CloudCredentialsStore(environment.DataDirectory).Read(projectId)?.ApiKey is { } saved && string.IsNullOrWhiteSpace(saved) is false ? saved.Trim() : null;

    private string? GetVariable(string name) => environment.GetVariable(name) is { Length: > 0 } value && string.IsNullOrWhiteSpace(value) is false ? value : null;
}
