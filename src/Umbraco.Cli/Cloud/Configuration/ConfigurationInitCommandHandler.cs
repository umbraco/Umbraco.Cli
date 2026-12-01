using System.Text;
using System.Xml;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Deploy.ProjectDetection;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.UserSecrets;

namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// <c>umbraco cloud configuration init</c>: sets the fixed <c>UserSecretsId</c> of the Umbraco Cloud project on the web project, saves the CI/CD API key from the
/// Umbraco Cloud Portal in the CLI's credentials file, so the commands run in the repository use them, then pulls the configuration into the user secrets.
/// </summary>
internal sealed class ConfigurationInitCommandHandler
{
    /// <summary>
    /// The last line of the text output when values were written.
    /// </summary>
    internal const string ReadInDevelopment = "The site reads them when it runs in Development.";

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
    /// <param name="project">The <c>--project</c> option: the project file, or a directory containing it.</param>
    /// <param name="noPull">Whether to only save the credentials (<c>--no-pull</c>).</param>
    /// <param name="nonInteractive">Whether to never prompt (<c>--non-interactive</c>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<int> HandleAsync(string? projectId, string? project, bool noPull, bool nonInteractive, CancellationToken cancellationToken)
    {
        bool interactive = nonInteractive is false && _environment.IsInputRedirected is false && _environment.IsErrorRedirected is false;

        // Found before asking for anything else, as there's nothing to set up without it
        string csprojPath = project is null
            ? await FindWebProjectAsync(interactive, cancellationToken)
            : ProjectLocator.Locate(project, _environment.CurrentDirectory, noProjectHint: "Point --project at the Umbraco project's .csproj, or a directory containing it.");
        string resolvedProjectId = ProjectIds.Normalize(await ResolveProjectIdAsync(projectId, csprojPath, interactive, cancellationToken));
        var credentials = new CloudCredentials(resolvedProjectId, await ResolveApiKeyAsync(resolvedProjectId, interactive, cancellationToken));

        // Check the credentials before saving them, so a mistyped key isn't kept
        _reporter.Info("Checking the project ID and CI/CD API key with Umbraco Cloud.");
        await _cloudApiClient.GetLatestDeploymentIdAsync(credentials, environmentAlias: null, includeActive: false, cancellationToken);

        LocalConfigurationPuller.SetUpResult setUp = await _puller.SetUpAsync(resolvedProjectId, credentials.ApiKey, csprojPath, saveApiKey: true, pull: noPull is false, cancellationToken);

        var result = new ConfigurationInitResult
        {
            Project = csprojPath,
            ProjectId = resolvedProjectId,
            UserSecretsId = setUp.Id.UserSecretsId,
            SecretsFile = UserSecretsPath.For(setUp.Id.UserSecretsId, _environment),
            CredentialsFile = new CloudCredentialsStore(_environment.DataDirectory).PathFor(resolvedProjectId),
            CsprojUpdated = setUp.Id.Changed,
            CopiedValues = setUp.CopiedValues,
            Configuration = setUp.Configuration,
            Environment = setUp.Environment,
            Names = setUp.Names,
            Removed = setUp.Removed,
        };
        _output.Write(result, CliJsonContext.Default.ConfigurationInitResult, _ => FormatText(result, setUp.Id.PreviousId, _environment.CurrentDirectory));
        return ExitCodes.Success;
    }

    /// <summary>
    /// Gets the project ID from the option or the environment variable. Otherwise it's asked for, with the repository's (from the fixed <c>UserSecretsId</c> of the
    /// web project, else the Umbraco project's <c>umbraco-cloud.json</c>) as the default, or that one is used without asking.
    /// </summary>
    private async Task<string> ResolveProjectIdAsync(string? option, string csprojPath, bool interactive, CancellationToken cancellationToken)
    {
        string? value = string.IsNullOrWhiteSpace(option) ? GetProcessVariable(CloudCredentialsResolver.ProjectIdVariable) : option;
        if (string.IsNullOrWhiteSpace(value))
        {
            string? known = FindInRepository(csprojPath);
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
    /// or the one saved in the CLI's credentials file is used without asking.
    /// </summary>
    private async Task<string> ResolveApiKeyAsync(string projectId, bool interactive, CancellationToken cancellationToken)
    {
        string? value = GetProcessVariable(CloudCredentialsResolver.ApiKeyVariable)
            ?? (interactive ? await _prompter.AskSecretAsync(ApiKeyQuestion, cancellationToken) : new CloudCredentialsStore(_environment.DataDirectory).Read(projectId)?.ApiKey);

        return string.IsNullOrWhiteSpace(value)
            ? throw new UsageException("No CI/CD API key was specified.", $"{CloudCredentialsResolver.ApiKeyHint} Or run the command in a terminal to be asked for it.")
            : value.Trim();
    }

    /// <summary>
    /// Gets a variable set in the process environment, ignoring an empty one.
    /// </summary>
    private string? GetProcessVariable(string name) => _environment.GetVariable(name) is { Length: > 0 } value ? value : null;

    /// <summary>
    /// Finds the project ID of the repository: the fixed <c>UserSecretsId</c> of the web project, else the <c>umbraco-cloud.json</c> found from the current directory.
    /// </summary>
    private string? FindInRepository(string csprojPath)
    {
        try
        {
            return CsprojUserSecretsId.ProjectIdOf(CsprojUserSecretsId.Read(csprojPath))
                ?? (UmbracoCloudJsonProjectId.Discover(_environment.CurrentDirectory) is string path ? UmbracoCloudJsonProjectId.Find(path) : null);
        }
        catch (Exception exception) when (exception is CliException or XmlException)
        {
            // An invalid file: there's just no default
            return null;
        }
    }

    /// <summary>
    /// Finds the project file to set the <c>UserSecretsId</c> on (see <see cref="WebProjectLocator.FindProjectToSetUp" />). One in another directory than the current
    /// one (found through a <c>.umbraco</c> file or the search below) is confirmed first when the command is interactive, as the command edits it.
    /// </summary>
    /// <exception cref="UsageException">There's none, there are several, the one found is outside the repository, or it wasn't confirmed.</exception>
    private async Task<string> FindWebProjectAsync(bool interactive, CancellationToken cancellationToken)
    {
        string currentDirectory = _environment.CurrentDirectory;
        string csprojPath = WebProjectLocator.FindProjectToSetUp(currentDirectory)
            ?? throw new UsageException("No Umbraco project was found.", "Run the command in the directory of the Umbraco project, or point to its .csproj with --project.");

        if (interactive
            && IsCurrentDirectory(Path.GetDirectoryName(csprojPath)!, currentDirectory) is false
            && await _prompter.ConfirmAsync($"Set the UserSecretsId on {Path.GetRelativePath(currentDirectory, csprojPath)}?", true, cancellationToken) is false)
        {
            throw new UsageException("No project was set up.", "Run the command in the directory of the Umbraco project, or point to its .csproj with --project.");
        }

        return csprojPath;
    }

    private static bool IsCurrentDirectory(string directory, string currentDirectory)
        => string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(currentDirectory)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// Describes where pulled values came from, for example <c> from the development environment</c> (empty when Umbraco Cloud doesn't say).
    /// </summary>
    internal static string FromEnvironment(string? environment) => environment is null ? string.Empty : $" from the {environment} environment";

    /// <summary>
    /// Describes the pulled values, for example <c>Wrote 17 configuration values from the development environment</c>.
    /// </summary>
    internal static string DescribeWritten(int count, string? environment)
        => $"Wrote {count} configuration value{(count == 1 ? string.Empty : "s")}{FromEnvironment(environment)}";

    /// <summary>
    /// Names the user secrets of a project, for example <c>the user secrets of src/MySite/MySite.csproj (umbraco-cloud-…)</c>.
    /// </summary>
    internal static string DescribeUserSecrets(string csprojPath, string userSecretsId, string currentDirectory)
        => $"the user secrets of {Path.GetRelativePath(currentDirectory, csprojPath)} ({userSecretsId})";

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

    /// <summary>
    /// Lists the keys of the previous pull that were removed, when there are any.
    /// </summary>
    internal static void AppendRemoved(StringBuilder text, IReadOnlyList<string> removed, string indent)
    {
        if (removed.Count == 0)
        {
            return;
        }

        text.AppendLine($"{indent}Removed {removed.Count} value{(removed.Count == 1 ? string.Empty : "s")} of the previous pull that Umbraco Cloud no longer has:");
        AppendNames(text, removed, indent + "  ");
    }

    private static string FormatText(ConfigurationInitResult result, string? previousId, string currentDirectory)
    {
        var text = new StringBuilder();
        text.AppendLine($"Saved the CI/CD API key of Umbraco Cloud project {result.ProjectId} to {result.CredentialsFile}.");
        if (result.CsprojUpdated)
        {
            text.AppendLine($"  Set UserSecretsId in {Path.GetRelativePath(currentDirectory, result.Project)}. Commit it, so your team uses the same user secrets.");
        }

        if (result.CopiedValues > 0)
        {
            text.AppendLine($"  Copied {result.CopiedValues} of your own values from the previous user secrets ({previousId}).");
        }

        if (result.Configuration == "pulled")
        {
            if (result.Names.Count == 0)
            {
                text.AppendLine($"  Umbraco Cloud has no configuration for this project{FromEnvironment(result.Environment)}.");
            }
            else
            {
                text.AppendLine($"  {DescribeWritten(result.Names.Count, result.Environment)} to {DescribeUserSecrets(result.Project, result.UserSecretsId, currentDirectory)}:");
                AppendNames(text, result.Names, "    ");
                text.AppendLine($"  {ReadInDevelopment}");
            }

            AppendRemoved(text, result.Removed, "  ");
        }
        else
        {
            text.AppendLine("  Pull the configuration with 'umbraco cloud configuration pull'.");
        }

        return text.ToString().TrimEnd();
    }
}
