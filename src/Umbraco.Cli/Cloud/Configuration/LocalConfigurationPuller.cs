using System.Text.Json;
using System.Xml;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Deployments;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.UserSecrets;

namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// Pulls the configuration values and secrets for local development from Umbraco Cloud into the .NET user secrets of the web project, which the site reads when it runs
/// in Development. The project's <c>UserSecretsId</c> is the fixed <c>umbraco-cloud-{projectId}</c>, and the names of the pulled keys are kept in the CLI's
/// credentials file, so the next pull replaces only those and keeps the developer's own user secrets.
/// </summary>
internal sealed class LocalConfigurationPuller
{
    /// <summary>
    /// The hint of the warning when a pull fails, for a project whose CI/CD API key is saved, so <c>pull</c> can be run again.
    /// </summary>
    public const string PullRetryHint = "Run 'umbraco cloud configuration pull' to try again.";

    /// <summary>
    /// The variables that are never pulled: the credentials the pull needs, which come from the Umbraco Cloud Portal, and the variables that are only read from
    /// the process environment: the API URL, which decides where the CI/CD API key is sent, and the Docker image tag, which decides which container image a deployment runs.
    /// </summary>
    private static readonly string[] NotPulledVariables =
    [
        CloudCredentialsResolver.ProjectIdVariable,
        CloudCredentialsResolver.ApiKeyVariable,
        ServiceRegistration.ApiUrlVariable,
        DeploymentsCreateCommandHandler.DockerImageTagVariable,
    ];

    private readonly ICloudApiClient _cloudApiClient;
    private readonly EnvironmentAliasExplainer _explainer;
    private readonly IEnvironment _environment;
    private readonly IReporter _reporter;

    public LocalConfigurationPuller(ICloudApiClient cloudApiClient, EnvironmentAliasExplainer explainer, IEnvironment environment, IReporter reporter)
    {
        _cloudApiClient = cloudApiClient;
        _explainer = explainer;
        _environment = environment;
        _reporter = reporter;
    }

    private CloudCredentialsStore CredentialsStore => new(_environment.DataDirectory);

    /// <param name="credentials">The project and CI/CD API key.</param>
    /// <param name="environmentAlias">The alias of the environment to pull the configuration of, or <see langword="null" /> for the API's default (the leftmost mainline environment).</param>
    /// <param name="directory">The directory the web project is found from (see <see cref="WebProjectLocator.FindCloudProject" />).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="UsageException">The web project doesn't have the fixed <c>UserSecretsId</c> of the project.</exception>
    /// <exception cref="CliException">The values couldn't be pulled, or the user secrets or credentials file can't be read.</exception>
    public async Task<ConfigurationPullResult> PullAsync(CloudCredentials credentials, string? environmentAlias, string directory, CancellationToken cancellationToken)
    {
        string projectId = ProjectIds.Normalize(credentials.ProjectId);
        WebProject? project = WebProjectLocator.FindCloudProject(directory);
        if (project is null || project.ProjectId != projectId)
        {
            string where = (project?.CsprojPath ?? WebProjectLocator.FindProject(directory)) is string csproj
                ? Path.GetRelativePath(Path.GetFullPath(directory), csproj)
                : "This repository";
            throw new UsageException($"{where} has no UserSecretsId for Umbraco Cloud project {projectId}.", "Run 'umbraco cloud configuration connect'.");
        }

        Pulled pulled = await PullIntoAsync(credentials with { ProjectId = projectId }, environmentAlias, project.UserSecretsId, project.CsprojPath, cancellationToken);
        return new ConfigurationPullResult
        {
            Project = project.CsprojPath,
            UserSecretsId = project.UserSecretsId,
            SecretsFile = pulled.SecretsFile,
            Environment = pulled.Environment,
            Names = pulled.Names,
            Removed = pulled.Removed,
        };
    }

    /// <summary>
    /// Copies the developer's own values from the user secrets of the <c>UserSecretsId</c> a project used before into those of its new one: every key the new store
    /// doesn't have, except the keys pulled for the previous Cloud project when the previous ID was another project's fixed ID. The old store isn't changed.
    /// </summary>
    /// <param name="previousId">The replaced <c>UserSecretsId</c>, as written in the project file, or <c>null</c> when there was none.</param>
    /// <param name="newId">The new <c>UserSecretsId</c>.</param>
    /// <returns>The number of values copied.</returns>
    /// <remarks>A store that can't be read or written only warns: no values are copied.</remarks>
    public int CopyOwnValues(string? previousId, string newId)
    {
        if (previousId is null)
        {
            return 0;
        }

        if (UserSecretsPath.IsValidId(previousId) is false)
        {
            _reporter.Warning($"The previous UserSecretsId '{previousId}' isn't a valid folder name, so no values were copied from its user secrets.");
            return 0;
        }

        string oldPath = UserSecretsPath.For(previousId, _environment);
        if (File.Exists(oldPath) is false)
        {
            return 0;
        }

        IReadOnlyDictionary<string, string> oldValues;
        try
        {
            oldValues = UserSecretsFile.Load(oldPath).Flatten();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            _reporter.Warning($"The user secrets of the previous UserSecretsId '{previousId}' can't be read, so no values were copied from them.");
            return 0;
        }

        // Another Cloud project's pulled values don't belong to this one
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (CsprojUserSecretsId.ProjectIdOf(previousId) is string previousProjectId && previousProjectId != CsprojUserSecretsId.ProjectIdOf(newId))
        {
            CloudCredentialsFile? previous;
            try
            {
                previous = CredentialsStore.Read(previousProjectId);
            }
            catch (CliException)
            {
                _reporter.Warning($"The CLI's credentials file of Umbraco Cloud project {previousProjectId} can't be read, so it isn't known which values were pulled for it; no values were copied from the user secrets of '{previousId}'.");
                return 0;
            }

            excluded.UnionWith(previous?.PulledKeys ?? []);
        }

        string newPath = UserSecretsPath.For(newId, _environment);
        try
        {
            UserSecretsFile secrets = LoadSecrets(newPath);
            IReadOnlyDictionary<string, string> existing = secrets.Flatten();
            int copied = 0;
            foreach ((string key, string value) in oldValues)
            {
                if (excluded.Contains(key) is false && existing.ContainsKey(key) is false)
                {
                    secrets.Set(key, value);
                    copied++;
                }
            }

            if (copied > 0)
            {
                secrets.Save(newPath);
            }

            return copied;
        }
        catch (Exception exception) when (exception is CliException or IOException or UnauthorizedAccessException)
        {
            // Like an old store that can't be read: the UserSecretsId is set all the same, and the values can be copied by hand
            _reporter.Warning($"The user secrets file {newPath} can't be read or written, so no values were copied into it from the user secrets of '{previousId}'.", "Fix or delete it, then run 'umbraco cloud configuration connect' again.");
            return 0;
        }
    }

    /// <summary>
    /// Makes the <c>UserSecretsId</c> of the project file the fixed ID of the project, and copies the developer's own values when it replaced another ID (see <see cref="CopyOwnValues" />).
    /// </summary>
    /// <exception cref="UsageException">The project file isn't valid XML (the message names the file, never its content), or is a symbolic link.</exception>
    private (CsprojUserSecretsId.EnsureResult Id, int CopiedValues) EnsureUserSecretsId(string csprojPath, string projectId)
    {
        CsprojUserSecretsId.EnsureResult id;
        try
        {
            id = CsprojUserSecretsId.Ensure(csprojPath, projectId);
        }
        catch (XmlException)
        {
            // The exception's message can quote the file
            throw new UsageException($"{csprojPath} isn't a valid project file, so its UserSecretsId can't be set.", "Fix the project file, then run the command again.");
        }

        return (id, CopyOwnValues(id.PreviousId, id.UserSecretsId));
    }

    /// <summary>
    /// Sets the fixed <c>UserSecretsId</c> on the project file (copying the developer's own values when it replaced another ID), saves the CI/CD API key in the
    /// CLI's credentials file when <paramref name="saveApiKey" /> is <c>true</c> (keeping the names of the pulled keys), then pulls the values into the user secrets
    /// of that ID when <paramref name="pull" /> is <c>true</c> and there's a key. A failed pull only warns. Shared by <c>umbraco cloud configuration connect</c>, which
    /// saves the key, <c>umbraco new</c>, which saves a typed (or reused saved) key but never one from the environment variable, and <c>umbraco cloud prepare</c>, which never does.
    /// </summary>
    /// <param name="projectId">The Cloud project ID.</param>
    /// <param name="apiKey">The CI/CD API key to pull with, or <c>null</c> when there's none.</param>
    /// <param name="csprojPath">The project file of the web project.</param>
    /// <param name="saveApiKey">Whether to save <paramref name="apiKey" /> in the credentials file.</param>
    /// <param name="pull">Whether to pull the values.</param>
    /// <param name="retryHint">The hint of the warning when the pull fails, or <c>null</c> for <see cref="PullRetryHint" />.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was done; the configuration is <c>skipped</c> when it wasn't pulled.</returns>
    /// <exception cref="UsageException"><paramref name="projectId" /> isn't a GUID, or the project file isn't valid XML or is a symbolic link.</exception>
    /// <exception cref="CliException">The user secrets or the credentials file can't be read.</exception>
    public async Task<SetUpResult> SetUpAsync(string projectId, string? apiKey, string csprojPath, bool saveApiKey, bool pull, string? retryHint, CancellationToken cancellationToken)
    {
        projectId = ProjectIds.Normalize(projectId);
        (CsprojUserSecretsId.EnsureResult id, int copied) = EnsureUserSecretsId(csprojPath, projectId);

        if (saveApiKey && apiKey is not null)
        {
            CloudCredentialsStore store = CredentialsStore;
            CloudCredentialsFile saved = store.Read(projectId) ?? new CloudCredentialsFile { ProjectId = projectId };
            store.Write(saved with { ProjectId = projectId, ApiKey = apiKey });
        }

        if (pull is false || apiKey is null)
        {
            return new SetUpResult(id, copied, "skipped", null, [], []);
        }

        try
        {
            _reporter.Info("Pulling the configuration from Umbraco Cloud.");
            Pulled pulled = await PullIntoAsync(new CloudCredentials(projectId, apiKey), environmentAlias: null, id.UserSecretsId, csprojPath, cancellationToken);
            return new SetUpResult(id, copied, "pulled", pulled.Environment, pulled.Names, pulled.Removed);
        }
        catch (Exception exception) when (IsPullFailure(exception, cancellationToken))
        {
            WarnPullFailed(exception, retryHint ?? PullRetryHint);
            return new SetUpResult(id, copied, "failed", null, [], []);
        }
    }

    private static bool IsPullFailure(Exception exception, CancellationToken cancellationToken)
        => exception is CliException or HttpRequestException or IOException or UnauthorizedAccessException
            || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested is false);

    private void WarnPullFailed(Exception exception, string hint)
        => _reporter.Warning($"Couldn't pull the configuration from Umbraco Cloud: {exception.Message}", hint);

    /// <summary>
    /// Fetches the values, then writes them to the user secrets of <paramref name="userSecretsId" /> in one edit (removing the keys of the previous pull that
    /// aren't pulled any more) and saves the names of the pulled keys in the credentials file. Nothing is written when the request fails.
    /// When an <c>Umbraco:Cloud</c> value was pulled, the temporary <see cref="UmbracoCloudEnvironmentComposer" /> is added next to <paramref name="csprojPath" />.
    /// </summary>
    private async Task<Pulled> PullIntoAsync(CloudCredentials credentials, string? environmentAlias, string userSecretsId, string csprojPath, CancellationToken cancellationToken)
    {
        (string? environment, IReadOnlyDictionary<string, string> values) = await FetchAsync(credentials, environmentAlias, cancellationToken);

        CloudCredentialsStore store = CredentialsStore;
        CloudCredentialsFile saved = store.Read(credentials.ProjectId) ?? new CloudCredentialsFile { ProjectId = credentials.ProjectId };
        string secretsPath = UserSecretsPath.For(userSecretsId, _environment);
        UserSecretsFile secrets = LoadSecrets(secretsPath);

        var removed = new List<string>();
        foreach (string stale in saved.PulledKeys.Where(key => values.ContainsKey(key) is false))
        {
            try
            {
                if (secrets.Remove(stale))
                {
                    removed.Add(stale);
                }
            }
            catch (CliException)
            {
                // The developer has made it part of an array of their own, which the CLI doesn't edit; it isn't worth failing the pull for
                _reporter.Warning($"The user secret '{stale}' of the previous pull is now an array element in {secretsPath}, so it was left there.", "Remove it from secrets.json yourself if it isn't needed.");
            }
        }

        foreach ((string key, string value) in values)
        {
            secrets.Set(key, value);
        }

        List<string> names = values.Keys.Order(StringComparer.Ordinal).ToList();

        // Record the new keys before writing them, so that if a write fails, a later pull can still remove every key this one wrote
        CloudCredentialsFile pulled = saved with { ProjectId = credentials.ProjectId };
        store.Write(pulled with { PulledKeys = [.. saved.PulledKeys.Union(names, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal)] });
        secrets.Save(secretsPath);
        store.Write(pulled with { PulledKeys = names });

        // TEMPORARY until Umbraco Deploy reads Umbraco:Cloud from the app configuration (see UmbracoCloudEnvironmentComposer)
        UmbracoCloudEnvironmentComposer.AddIfNeeded(csprojPath, names, _environment.CurrentDirectory, _reporter);
        return new Pulled(secretsPath, environment, names, [.. removed.Order(StringComparer.Ordinal)]);
    }

    /// <exception cref="CliException">The file can't be read or isn't valid JSON (the message names the file, never its content).</exception>
    private static UserSecretsFile LoadSecrets(string path)
    {
        try
        {
            return UserSecretsFile.Load(path);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // The exception's message can quote the file, which holds secrets
            throw new CliException($"The user secrets file {path} can't be read as JSON, so it can't be updated.", hint: "Fix or delete it, then run the command again.");
        }
    }

    /// <returns>The alias of the environment the configuration is for (when Umbraco Cloud says), and the values to write by configuration key.</returns>
    private async Task<(string? Environment, IReadOnlyDictionary<string, string> Values)> FetchAsync(CloudCredentials credentials, string? environmentAlias, CancellationToken cancellationToken)
    {
        ProjectConfiguration configuration;
        try
        {
            configuration = await _cloudApiClient.GetConfigurationAsync(credentials, environmentAlias, cancellationToken);
        }
        catch (CliException exception) when (environmentAlias is not null
            && (exception is UsageException || (exception is CloudApiException apiException && EnvironmentAliasExplainer.MayBeTheAlias(apiException.StatusCode))))
        {
            // Only now are the environments looked up, to name the available aliases when the alias is what's wrong
            // (a UsageException here is the API's "Environment was not found")
            if (await _explainer.ExplainAsync(credentials, environmentAlias, deploying: false, cancellationToken) is { } explained)
            {
                throw explained;
            }

            throw;
        }

        // User secrets are JSON configuration, which (unlike environment variables) doesn't read __ as a section separator
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string name, string value) in configuration.Variables)
        {
            string key = name.Replace("__", ":", StringComparison.Ordinal);
            if (NotPulledVariables.Contains(name, StringComparer.OrdinalIgnoreCase) || NotPulledVariables.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (key.Split(':').Any(segment => segment.Trim().Length == 0))
            {
                throw new CliException($"Umbraco Cloud returned a value with the name '{name}', which isn't a valid configuration key.");
            }

            values[key] = value;
        }

        return (configuration.EnvironmentAlias, values);
    }

    /// <param name="SecretsFile">The path of the <c>secrets.json</c> written.</param>
    /// <param name="Environment">The alias of the environment the configuration was pulled from, when Umbraco Cloud says.</param>
    /// <param name="Names">The configuration keys pulled, in ordinal order.</param>
    /// <param name="Removed">The configuration keys of the previous pull that were removed, as Umbraco Cloud no longer has them, in ordinal order.</param>
    private sealed record Pulled(string SecretsFile, string? Environment, IReadOnlyList<string> Names, IReadOnlyList<string> Removed);

    /// <param name="Id">What happened to the project file's <c>UserSecretsId</c>.</param>
    /// <param name="CopiedValues">The number of the developer's own values copied from the user secrets of the replaced ID.</param>
    /// <param name="Configuration"><c>pulled</c>, <c>failed</c> or <c>skipped</c>.</param>
    /// <param name="Environment">The alias of the environment the configuration was pulled from, when it was pulled and Umbraco Cloud says.</param>
    /// <param name="Names">The configuration keys pulled.</param>
    /// <param name="Removed">The configuration keys of the previous pull that were removed.</param>
    internal sealed record SetUpResult(CsprojUserSecretsId.EnsureResult Id, int CopiedValues, string Configuration, string? Environment, IReadOnlyList<string> Names, IReadOnlyList<string> Removed);
}
