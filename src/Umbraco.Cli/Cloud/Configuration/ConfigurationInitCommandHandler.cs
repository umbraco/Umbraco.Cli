using System.Text;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// <c>umbraco cloud configuration init</c>: saves the project ID and CI/CD API key from the Umbraco Cloud Portal in the <see cref="LocalEnvironmentFile" />,
/// so the commands run in the repository use them, then pulls the configuration with them (see ADR 0010).
/// </summary>
internal sealed class ConfigurationInitCommandHandler
{
    private const string ProjectIdQuestion = "Umbraco Cloud project ID:";

    private const string ApiKeyQuestion = "CI/CD API key:";

    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly LocalConfigurationPuller _puller;
    private readonly IPrompter _prompter;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public ConfigurationInitCommandHandler(IEnvironment environment, ICloudApiClient cloudApiClient, LocalConfigurationPuller puller, IPrompter prompter, IOutput output, IReporter reporter)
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
            await ResolveProjectIdAsync(projectId, interactive, cancellationToken),
            await ResolveApiKeyAsync(interactive, cancellationToken));

        // Check the credentials before saving them, so a mistyped key isn't kept
        _reporter.Info("Checking the project ID and CI/CD API key with Umbraco Cloud.");
        await _cloudApiClient.GetLatestDeploymentIdAsync(credentials, environmentAlias: null, includeActive: false, cancellationToken);

        LocalConfigurationPuller.SaveResult saved = await _puller.SaveAndPullAsync(credentials, _environment.CurrentDirectory, pull: noPull is false, cancellationToken);

        var result = new ConfigurationInitResult
        {
            File = saved.File.Path,
            ProjectId = credentials.ProjectId,
            Configuration = saved.Configuration,
            Environment = saved.Environment,
            Names = saved.Names,
            GitignoreUpdated = saved.GitignoreUpdated,
            InGitRepository = saved.File.RepositoryRoot is not null,
        };
        _output.Write(result, CliJsonContext.Default.ConfigurationInitResult, _ => FormatText(result));
        return ExitCodes.Success;
    }

    /// <summary>
    /// Gets the project ID from the option or the environment variable. Otherwise it's asked for, with the saved one (or the one in the Umbraco project's
    /// <c>umbraco-cloud.json</c>) as the default, or that one is used without asking.
    /// </summary>
    private async Task<string> ResolveProjectIdAsync(string? option, bool interactive, CancellationToken cancellationToken)
    {
        string? value = string.IsNullOrWhiteSpace(option) ? GetProcessVariable(CloudCredentialsResolver.ProjectIdVariable) : option;
        if (string.IsNullOrWhiteSpace(value))
        {
            string? known = GetFileVariable(CloudCredentialsResolver.ProjectIdVariable) ?? FindInUmbracoCloudJson();
            value = interactive ? await _prompter.AskAsync(ProjectIdQuestion, known ?? string.Empty, cancellationToken) : known;
        }

        return string.IsNullOrWhiteSpace(value)
            ? throw new UsageException(
                "No Umbraco Cloud project ID was specified.",
                $"Use --project-id or set the {CloudCredentialsResolver.ProjectIdVariable} environment variable to the project ID from the Umbraco Cloud Portal (Configuration > CI/CD Flow).")
            : value.Trim();
    }

    /// <summary>
    /// Gets the CI/CD API key from the environment variable. Otherwise it's asked for again (also when one is saved, so a new key can be entered),
    /// or the saved one is used without asking.
    /// </summary>
    private async Task<string> ResolveApiKeyAsync(bool interactive, CancellationToken cancellationToken)
    {
        string? value = GetProcessVariable(CloudCredentialsResolver.ApiKeyVariable)
            ?? (interactive ? await _prompter.AskSecretAsync(ApiKeyQuestion, cancellationToken) : GetFileVariable(CloudCredentialsResolver.ApiKeyVariable));

        return string.IsNullOrWhiteSpace(value)
            ? throw new UsageException("No CI/CD API key was specified.", $"{CloudCredentialsResolver.ApiKeyHint} Or run the command in a terminal to be asked for it.")
            : value.Trim();
    }

    /// <summary>
    /// Gets a variable set in the process environment, ignoring an empty one.
    /// </summary>
    private string? GetProcessVariable(string name) => _environment.GetVariable(name) is { Length: > 0 } value ? value : null;

    /// <summary>
    /// Gets a variable saved in the repository's <see cref="LocalEnvironmentFile" />, ignoring an empty one.
    /// </summary>
    private string? GetFileVariable(string name)
        => LocalEnvironmentFile.Find(_environment.CurrentDirectory) is string path
            && LocalEnvironmentFile.Read(path).TryGetValue(name, out string? value)
            && value.Length > 0 ? value : null;

    private string? FindInUmbracoCloudJson()
    {
        try
        {
            return UmbracoCloudJsonProjectId.Discover(_environment.CurrentDirectory) is string path ? UmbracoCloudJsonProjectId.Find(path) : null;
        }
        catch (CliException)
        {
            // Several projects, or an invalid file: there's just no default
            return null;
        }
    }

    /// <summary>
    /// Describes where pulled values came from, for example <c> from the development environment</c> (empty when Umbraco Cloud doesn't say).
    /// </summary>
    internal static string FromEnvironment(string? environment) => environment is null ? string.Empty : $" from the {environment} environment";

    /// <summary>
    /// Lists the names of the pulled values, one per line, so a long list stays readable.
    /// </summary>
    internal static void AppendNames(StringBuilder text, IReadOnlyList<string> names, string indent)
    {
        foreach (string name in names)
        {
            text.AppendLine($"{indent}- {name}");
        }
    }

    private static string FormatText(ConfigurationInitResult result)
    {
        var text = new StringBuilder();
        text.AppendLine($"Saved the project ID ({result.ProjectId}) and CI/CD API key to {result.File}.");
        if (result.GitignoreUpdated)
        {
            text.AppendLine($"  Added /{LocalEnvironmentFile.FileName} to .gitignore, so it isn't committed.");
        }

        if (result.Configuration == "pulled")
        {
            text.AppendLine(result.Names.Count == 0
                ? $"  Umbraco Cloud has no configuration for this project{FromEnvironment(result.Environment)}."
                : $"  Pulled {result.Names.Count} configuration value{(result.Names.Count == 1 ? string.Empty : "s")}{FromEnvironment(result.Environment)}:");
            AppendNames(text, result.Names, "    ");
        }
        else
        {
            text.AppendLine("  Pull the configuration with 'umbraco cloud configuration pull'.");
        }

        text.Append("  The CLI uses these values in this repository; environment variables that are set take precedence.");
        return text.ToString();
    }
}
