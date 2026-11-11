using System.Text;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Secrets;

/// <summary>
/// <c>umbraco cloud secrets init</c>: saves the project ID and CI/CD API key from the Umbraco Cloud Portal in the <see cref="LocalEnvironmentFile" />,
/// so the commands run in the repository use them, then pulls the local development values with them (see ADR 0010).
/// </summary>
internal sealed class SecretsInitCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly LocalSecretsPuller _puller;
    private readonly IPrompter _prompter;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public SecretsInitCommandHandler(IEnvironment environment, ICloudApiClient cloudApiClient, LocalSecretsPuller puller, IPrompter prompter, IOutput output, IReporter reporter)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _puller = puller;
        _prompter = prompter;
        _output = output;
        _reporter = reporter;
    }

    /// <param name="projectId">The <c>--project-id</c> option.</param>
    /// <param name="noPull">Whether to only save the credentials (<c>--no-pull</c>).</param>
    /// <param name="nonInteractive">Whether to never prompt (<c>--non-interactive</c>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<int> HandleAsync(string? projectId, bool noPull, bool nonInteractive, CancellationToken cancellationToken)
    {
        bool interactive = nonInteractive is false && _environment.IsInputRedirected is false && _environment.IsErrorRedirected is false;
        var credentials = new CloudCredentials(
            await ResolveAsync(projectId, CloudCredentialsResolver.ProjectIdVariable, "Umbraco Cloud project ID:", secret: false, interactive, cancellationToken),
            await ResolveAsync(null, CloudCredentialsResolver.ApiKeyVariable, "CI/CD API key:", secret: true, interactive, cancellationToken));

        // Check the credentials before saving them, so a mistyped key isn't kept
        _reporter.Info("Checking the project ID and CI/CD API key with Umbraco Cloud.");
        await _cloudApiClient.GetLatestDeploymentIdAsync(credentials, environmentAlias: null, cancellationToken);

        // A non-production API (for testing Umbraco Cloud itself) is saved too, so the repository keeps using it
        string? apiUrl = _environment.GetVariable(ServiceRegistration.ApiUrlVariable) is { } url && string.IsNullOrWhiteSpace(url) is false ? url.Trim() : null;
        LocalSecretsPuller.LocalFile file = await _puller.SaveCredentialsAsync(credentials, apiUrl, _environment.CurrentDirectory, cancellationToken);
        if (file.InGitRepository is false)
        {
            _reporter.Warning($"'{_environment.CurrentDirectory}' isn't in a git repository, so {LocalEnvironmentFile.FileName} couldn't be added to a .gitignore; never commit it.");
        }

        (string secrets, IReadOnlyList<string> names) = noPull ? ("skipped", []) : await PullAsync(credentials, cancellationToken);

        var result = new SecretsInitResult
        {
            File = file.Path,
            ProjectId = credentials.ProjectId,
            ApiUrl = apiUrl,
            Secrets = secrets,
            Names = names,
            GitignoreUpdated = file.GitignoreUpdated,
            InGitRepository = file.InGitRepository,
        };
        _output.Write(result, CliJsonContext.Default.SecretsInitResult, _ => FormatText(result));
        return ExitCodes.Success;
    }

    /// <summary>
    /// Gets a value from the option, else the environment variable (or a <see cref="LocalEnvironmentFile" /> from an earlier init), else a prompt.
    /// </summary>
    private async Task<string> ResolveAsync(string? option, string variable, string question, bool secret, bool interactive, CancellationToken cancellationToken)
    {
        string? value = string.IsNullOrWhiteSpace(option) ? _environment.GetVariable(variable) : option;
        if (string.IsNullOrWhiteSpace(value) && interactive)
        {
            value = secret ? await _prompter.AskSecretAsync(question, cancellationToken) : await _prompter.AskAsync(question, string.Empty, cancellationToken);
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new UsageException(
                $"No {(secret ? "CI/CD API key" : "Umbraco Cloud project ID")} was specified.",
                secret
                    ? $"{CloudCredentialsResolver.ApiKeyHint} Or run the command in a terminal to be asked for it."
                    : $"Use --project-id or set the {variable} environment variable to the project ID from the Umbraco Cloud Portal (Configuration > CI/CD Flow).");
        }

        return value.Trim();
    }

    /// <summary>
    /// Pulls the local development values. A failure doesn't fail the init: the credentials are saved, and the values can be pulled later.
    /// </summary>
    private async Task<(string Secrets, IReadOnlyList<string> Names)> PullAsync(CloudCredentials credentials, CancellationToken cancellationToken)
    {
        try
        {
            _reporter.Info("Pulling the local development values from Umbraco Cloud.");
            SecretsPullResult pulled = await _puller.PullAsync(credentials, _environment.CurrentDirectory, cancellationToken);
            return ("pulled", pulled.Names);
        }
        catch (Exception exception) when (exception is CliException or HttpRequestException || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested is false))
        {
            _reporter.Warning($"Couldn't pull the local development values from Umbraco Cloud: {exception.Message}", "Run 'umbraco cloud secrets pull' to try again.");
            return ("failed", []);
        }
    }

    private static string FormatText(SecretsInitResult result)
    {
        var text = new StringBuilder();
        text.AppendLine(result.ApiUrl is null
            ? $"Saved the project ID ({result.ProjectId}) and CI/CD API key to {result.File}."
            : $"Saved the project ID ({result.ProjectId}), CI/CD API key and API URL ({result.ApiUrl}) to {result.File}.");
        if (result.GitignoreUpdated)
        {
            text.AppendLine($"  Added /{LocalEnvironmentFile.FileName} to .gitignore, so it isn't committed.");
        }

        if (result.Secrets == "pulled")
        {
            text.AppendLine(result.Names.Count == 0
                ? "  Umbraco Cloud has no local development values for this project."
                : $"  Pulled {result.Names.Count} local development value{(result.Names.Count == 1 ? string.Empty : "s")}: {string.Join(", ", result.Names)}.");
        }
        else
        {
            text.AppendLine("  Pull the local development values with 'umbraco cloud secrets pull'.");
        }

        text.Append("  The CLI uses these values in this repository; environment variables that are set take precedence.");
        return text.ToString();
    }
}
