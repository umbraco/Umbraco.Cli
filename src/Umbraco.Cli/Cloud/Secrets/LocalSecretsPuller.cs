using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Cloud.Secrets;

/// <summary>
/// Pulls the configuration values and secrets for local development from Umbraco Cloud into the <see cref="LocalEnvironmentFile" />
/// at the root of the repository, making sure git ignores it (see ADR 0010). The project ID and CI/CD API key the pull needs are saved
/// in the same file by <c>umbraco cloud secrets init</c>, and a pull keeps them.
/// </summary>
internal sealed class LocalSecretsPuller
{
    /// <summary>
    /// The variables the pull needs, which are never pulled: they come from the Umbraco Cloud Portal.
    /// </summary>
    private static readonly string[] CredentialVariables = [CloudCredentialsResolver.ProjectIdVariable, CloudCredentialsResolver.ApiKeyVariable];

    private readonly ICloudApiClient _cloudApiClient;
    private readonly IGit _git;

    public LocalSecretsPuller(ICloudApiClient cloudApiClient, IGit git)
    {
        _cloudApiClient = cloudApiClient;
        _git = git;
    }

    /// <param name="credentials">The project and CI/CD API key.</param>
    /// <param name="directory">A directory in the repository (the file is written at the root of its git work tree, or in this directory without git).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<SecretsPullResult> PullAsync(CloudCredentials credentials, string directory, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, string> pulled = LocalEnvironmentFile.Normalize(await _cloudApiClient.GetLocalDevelopmentValuesAsync(credentials, cancellationToken));
        Dictionary<string, string> values = pulled.Where(pair => CredentialVariables.Contains(pair.Key, StringComparer.Ordinal) is false).ToDictionary(StringComparer.Ordinal);

        LocalFile file = await PrepareAsync(directory, cancellationToken);

        // Keep the saved credentials: the pulled values replace the rest of the file
        IReadOnlyDictionary<string, string> existing = ReadExisting(file.Path);
        var written = new Dictionary<string, string>(values, StringComparer.Ordinal);
        foreach (string name in CredentialVariables)
        {
            if (existing.TryGetValue(name, out string? value))
            {
                written[name] = value;
            }
        }

        LocalEnvironmentFile.Write(file.Path, written);

        return new SecretsPullResult
        {
            File = file.Path,
            Names = values.Keys.Order(StringComparer.Ordinal).ToList(),
            GitignoreUpdated = file.GitignoreUpdated,
            InGitRepository = file.InGitRepository,
        };
    }

    /// <summary>
    /// Saves the project ID and CI/CD API key in the file, keeping the values already in it.
    /// </summary>
    /// <param name="credentials">The project and CI/CD API key.</param>
    /// <param name="directory">A directory in the repository (the file is written at the root of its git work tree, or in this directory without git).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<LocalFile> SaveCredentialsAsync(CloudCredentials credentials, string directory, CancellationToken cancellationToken)
    {
        LocalFile file = await PrepareAsync(directory, cancellationToken);

        var written = new Dictionary<string, string>(ReadExisting(file.Path), StringComparer.Ordinal)
        {
            [CloudCredentialsResolver.ProjectIdVariable] = credentials.ProjectId,
            [CloudCredentialsResolver.ApiKeyVariable] = credentials.ApiKey,
        };
        LocalEnvironmentFile.Write(file.Path, written);

        return file;
    }

    private static IReadOnlyDictionary<string, string> ReadExisting(string path)
        => File.Exists(path) ? LocalEnvironmentFile.Read(path) : new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Finds where the file goes, and makes sure git ignores it before anything is written, so the secrets can't be committed by accident.
    /// </summary>
    private async Task<LocalFile> PrepareAsync(string directory, CancellationToken cancellationToken)
    {
        string? repositoryRoot = await _git.GetRepositoryRootAsync(directory, cancellationToken);
        string root = repositoryRoot ?? Path.GetFullPath(directory);
        bool gitignoreUpdated = repositoryRoot is not null && await EnsureIgnoredAsync(repositoryRoot, cancellationToken);

        return new LocalFile(Path.Combine(root, LocalEnvironmentFile.FileName), gitignoreUpdated, repositoryRoot is not null);
    }

    private async Task<bool> EnsureIgnoredAsync(string repositoryRoot, CancellationToken cancellationToken)
    {
        if (await _git.IsIgnoredAsync(repositoryRoot, LocalEnvironmentFile.FileName, cancellationToken))
        {
            return false;
        }

        string gitignore = Path.Combine(repositoryRoot, ".gitignore");
        string existing = File.Exists(gitignore) ? File.ReadAllText(gitignore) : string.Empty;
        string separator = existing.Length == 0 ? string.Empty : existing.EndsWith('\n') ? "\n" : "\n\n";
        File.AppendAllText(gitignore, $"{separator}# Local development values pulled from Umbraco Cloud (umbraco cloud secrets pull)\n/{LocalEnvironmentFile.FileName}\n");
        return true;
    }

    /// <param name="Path">The full path of the file.</param>
    /// <param name="GitignoreUpdated">Whether the file was added to the repository's <c>.gitignore</c>.</param>
    /// <param name="InGitRepository">Whether the directory is in a git repository (else git can't be told to ignore the file).</param>
    internal sealed record LocalFile(string Path, bool GitignoreUpdated, bool InGitRepository);
}
