using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// Pulls the configuration values and secrets for local development from Umbraco Cloud into the <see cref="LocalEnvironmentFile" />
/// at the root of the repository, making sure git ignores it (see ADR 0010). The project ID and CI/CD API key the pull needs are saved in the
/// same file by <c>umbraco cloud configuration init</c>, and a pull keeps them.
/// </summary>
internal sealed class LocalConfigurationPuller
{
    /// <summary>
    /// The variables the pull needs, which are saved in the file but never pulled: they come from the Umbraco Cloud Portal.
    /// </summary>
    private static readonly string[] SavedVariables = [CloudCredentialsResolver.ProjectIdVariable, CloudCredentialsResolver.ApiKeyVariable];

    /// <summary>
    /// The variables that are only read from the process environment, so they're never saved in the file (and removed from it): the API URL,
    /// which decides where the CI/CD API key is sent, and the Docker image tag, which decides which container image a deployment runs.
    /// </summary>
    private static readonly string[] ProcessOnlyVariables = [ServiceRegistration.ApiUrlVariable, DeployCommandHandler.DockerImageTagVariable];

    /// <summary>
    /// The variables that are never pulled into the file: the saved ones, and the ones only read from the process environment.
    /// </summary>
    private static readonly string[] NotPulledVariables = [.. SavedVariables, .. ProcessOnlyVariables];

    private readonly ICloudApiClient _cloudApiClient;
    private readonly EnvironmentAliasExplainer _explainer;
    private readonly IGit _git;
    private readonly IReporter _reporter;

    public LocalConfigurationPuller(ICloudApiClient cloudApiClient, EnvironmentAliasExplainer explainer, IGit git, IReporter reporter)
    {
        _cloudApiClient = cloudApiClient;
        _explainer = explainer;
        _git = git;
        _reporter = reporter;
    }

    /// <param name="credentials">The project and CI/CD API key.</param>
    /// <param name="environmentAlias">The alias of the environment to pull the configuration of, or <see langword="null" /> for the API's default (the leftmost mainline environment).</param>
    /// <param name="directory">A directory in the repository (the file is written at the root of its git work tree, or in this directory without git, unless the CLI already uses a file above it).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="CliException">The values couldn't be pulled, the file is tracked by git, or it's saved for another project.</exception>
    public async Task<ConfigurationPullResult> PullAsync(CloudCredentials credentials, string? environmentAlias, string directory, CancellationToken cancellationToken)
    {
        LocalFile file = await LocateAsync(directory, cancellationToken);
        EnsureSameProject(file, credentials);

        // Pull before touching any file, so a failed pull leaves everything as it was
        (string? environment, IReadOnlyDictionary<string, string> values) = await FetchAsync(credentials, environmentAlias, cancellationToken);
        bool gitignoreUpdated = await EnsureIgnoredAsync(file, cancellationToken);
        WritePulled(file, values);

        return new ConfigurationPullResult
        {
            File = file.Path,
            Environment = environment,
            Names = values.Keys.Order(StringComparer.Ordinal).ToList(),
            GitignoreUpdated = gitignoreUpdated,
            InGitRepository = file.RepositoryRoot is not null,
        };
    }

    /// <summary>
    /// Pulls the values, warning instead of failing when they can't be pulled (the credentials stay saved, and the values can be pulled later).
    /// </summary>
    /// <returns><c>pulled</c> or <c>failed</c>, and the alias of the environment the configuration was pulled from (when it was pulled and Umbraco Cloud says).</returns>
    public async Task<(string Configuration, string? Environment)> TryPullAsync(CloudCredentials credentials, string directory, CancellationToken cancellationToken)
    {
        try
        {
            _reporter.Info("Pulling the configuration from Umbraco Cloud.");
            ConfigurationPullResult result = await PullAsync(credentials, environmentAlias: null, directory, cancellationToken);
            return ("pulled", result.Environment);
        }
        catch (Exception exception) when (IsPullFailure(exception, cancellationToken))
        {
            _reporter.Warning($"Couldn't pull the configuration from Umbraco Cloud: {exception.Message}", "Run 'umbraco cloud configuration pull' to try again.");
            return ("failed", null);
        }
    }

    /// <summary>
    /// Saves the project ID and CI/CD API key in the file, then pulls the values into it unless <paramref name="pull" /> is <c>false</c>.
    /// The values already in the file are kept, unless it was saved for another project.
    /// </summary>
    /// <param name="credentials">The project and CI/CD API key.</param>
    /// <param name="directory">A directory in the repository.</param>
    /// <param name="pull">Whether to pull the values after saving the credentials.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="CliException">The file is tracked by git.</exception>
    public async Task<SaveResult> SaveAndPullAsync(CloudCredentials credentials, string directory, bool pull, CancellationToken cancellationToken)
    {
        LocalFile file = await LocateAsync(directory, cancellationToken);
        bool gitignoreUpdated = await EnsureIgnoredAsync(file, cancellationToken);

        // The pulled values of another project don't belong to this one
        IReadOnlyDictionary<string, string> existing = ReadExisting(file.Path);
        bool otherProject = existing.TryGetValue(CloudCredentialsResolver.ProjectIdVariable, out string? savedProjectId) && savedProjectId != credentials.ProjectId;
        var written = existing
            .Where(pair => otherProject ? SavedVariables.Contains(pair.Key, StringComparer.Ordinal) : ProcessOnlyVariables.Contains(pair.Key, StringComparer.Ordinal) is false)
            .ToDictionary(StringComparer.Ordinal);
        written[CloudCredentialsResolver.ProjectIdVariable] = credentials.ProjectId;
        written[CloudCredentialsResolver.ApiKeyVariable] = credentials.ApiKey;

        LocalEnvironmentFile.Write(file.Path, written);

        if (pull is false)
        {
            return new SaveResult(file, gitignoreUpdated, "skipped", null, []);
        }

        try
        {
            _reporter.Info("Pulling the configuration from Umbraco Cloud.");
            (string? environment, IReadOnlyDictionary<string, string> values) = await FetchAsync(credentials, environmentAlias: null, cancellationToken);
            WritePulled(file, values);
            return new SaveResult(file, gitignoreUpdated, "pulled", environment, values.Keys.Order(StringComparer.Ordinal).ToList());
        }
        catch (Exception exception) when (IsPullFailure(exception, cancellationToken))
        {
            _reporter.Warning($"Couldn't pull the configuration from Umbraco Cloud: {exception.Message}", "Run 'umbraco cloud configuration pull' to try again.");
            return new SaveResult(file, gitignoreUpdated, "failed", null, []);
        }
    }

    private static bool IsPullFailure(Exception exception, CancellationToken cancellationToken)
        => exception is CliException or HttpRequestException or IOException or UnauthorizedAccessException
            || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested is false);

    /// <returns>The alias of the environment the configuration is for (when Umbraco Cloud says), and the values to write.</returns>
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

        IReadOnlyDictionary<string, string> pulled = LocalEnvironmentFile.Normalize(configuration.Variables);
        return (configuration.EnvironmentAlias, pulled.Where(pair => NotPulledVariables.Contains(pair.Key, StringComparer.Ordinal) is false).ToDictionary(StringComparer.Ordinal));
    }

    /// <summary>
    /// Replaces the pulled values in the file, keeping the saved variables.
    /// </summary>
    private static void WritePulled(LocalFile file, IReadOnlyDictionary<string, string> values)
    {
        IReadOnlyDictionary<string, string> existing = ReadExisting(file.Path);
        var written = new Dictionary<string, string>(values, StringComparer.Ordinal);
        foreach (string name in SavedVariables)
        {
            if (existing.TryGetValue(name, out string? value))
            {
                written[name] = value;
            }
        }

        LocalEnvironmentFile.Write(file.Path, written);
    }

    /// <summary>
    /// Refuses to mix the credentials saved for one project with the values of another.
    /// </summary>
    private static void EnsureSameProject(LocalFile file, CloudCredentials credentials)
    {
        if (ReadExisting(file.Path).TryGetValue(CloudCredentialsResolver.ProjectIdVariable, out string? savedProjectId) && savedProjectId != credentials.ProjectId)
        {
            throw new UsageException(
                $"{file.Path} is saved for the Umbraco Cloud project {savedProjectId}, not {credentials.ProjectId}.",
                "Run 'umbraco cloud configuration init' to switch this repository to another project.");
        }
    }

    private static IReadOnlyDictionary<string, string> ReadExisting(string path)
        => File.Exists(path) ? LocalEnvironmentFile.Read(path) : new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Finds the file the CLI uses for <paramref name="directory" /> (the nearest one above it, within the repository), else where a new one goes:
    /// the root of the git work tree, or <paramref name="directory" /> without git. Refuses a file that git tracks, as it would be committed.
    /// </summary>
    private async Task<LocalFile> LocateAsync(string directory, CancellationToken cancellationToken)
    {
        string fullDirectory = Path.GetFullPath(directory);
        string? repositoryRoot = await _git.GetRepositoryRootAsync(fullDirectory, cancellationToken);
        string root = repositoryRoot ?? fullDirectory;

        string path = LocalEnvironmentFile.Find(fullDirectory) is string found && (repositoryRoot is null || IsUnder(found, repositoryRoot))
            ? found
            : Path.Combine(root, LocalEnvironmentFile.FileName);

        if (repositoryRoot is not null && await _git.IsTrackedAsync(repositoryRoot, RelativePath(repositoryRoot, path), cancellationToken))
        {
            throw new CliException(
                $"{path} is committed to git, so secrets saved in it would be committed too.",
                ExitCodes.Error,
                hint: $"Remove it from git (git rm --cached {RelativePath(repositoryRoot, path)}) and commit that, then run the command again.");
        }

        return new LocalFile(path, repositoryRoot);
    }

    /// <summary>
    /// Makes sure git ignores the file before anything is written, so the secrets can't be committed by accident. Outside a git repository,
    /// it's added to the <c>.gitignore</c> next to it, so it's ignored once the directory is a repository.
    /// </summary>
    /// <returns>Whether the file was added to a <c>.gitignore</c>.</returns>
    private async Task<bool> EnsureIgnoredAsync(LocalFile file, CancellationToken cancellationToken)
    {
        if (file.RepositoryRoot is null)
        {
            return LocalEnvironmentFile.AddToGitignore(Path.GetDirectoryName(file.Path)!);
        }

        return await _git.IsIgnoredAsync(file.RepositoryRoot, RelativePath(file.RepositoryRoot, file.Path), cancellationToken) is false
            && LocalEnvironmentFile.AddToGitignore(Path.GetDirectoryName(file.Path)!, notIgnoredByGit: true);
    }

    private static bool IsUnder(string path, string directory)
        => Path.GetRelativePath(directory, path) is var relative && relative.StartsWith("..", StringComparison.Ordinal) is false && Path.IsPathRooted(relative) is false;

    private static string RelativePath(string repositoryRoot, string path) => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/');

    /// <param name="Path">The full path of the file.</param>
    /// <param name="RepositoryRoot">The root of the git work tree, or <c>null</c> outside a git repository.</param>
    internal sealed record LocalFile(string Path, string? RepositoryRoot);

    /// <param name="File">The file the credentials were saved in.</param>
    /// <param name="GitignoreUpdated">Whether the file was added to a <c>.gitignore</c>.</param>
    /// <param name="Configuration"><c>pulled</c>, <c>failed</c> or <c>skipped</c>.</param>
    /// <param name="Environment">The alias of the environment the configuration was pulled from, when it was pulled and Umbraco Cloud says.</param>
    /// <param name="Names">The names of the pulled values.</param>
    internal sealed record SaveResult(LocalFile File, bool GitignoreUpdated, string Configuration, string? Environment, IReadOnlyList<string> Names);
}
