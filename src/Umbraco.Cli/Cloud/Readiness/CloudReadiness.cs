using System.Text;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.New;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.Cloud.Readiness;

/// <summary>
/// The steps that make an Umbraco project ready for Umbraco Cloud, apart from its packages (planned by <see cref="PackagePlan" />): the Cloud scaffold files and
/// <c>.umbraco</c>, and the local development configuration. Shared by <c>umbraco new</c> and <c>umbraco cloud prepare</c>.
/// </summary>
internal sealed class CloudReadiness(
    LocalConfigurationPuller configurationPuller,
    IEnvironment environment,
    TimeProvider timeProvider,
    IReporter reporter)
{
    /// <summary>
    /// Gets the files <see cref="AddScaffold" /> writes at the repository root: the README and <c>.umbraco</c> for Git deployments, none otherwise.
    /// </summary>
    public static IReadOnlyList<string> GetRootFileNames(bool gitDeployment)
        => [.. CloudScaffold.GetRootFileNames(gitDeployment), .. gitDeployment ? [DotUmbracoFile.FileName] : Array.Empty<string>()];

    public void WarnAboutLifecycle(UmbracoMajor major)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        switch (major.GetPhase(now))
        {
            case LifecyclePhase.Security:
                reporter.Warning($"Umbraco {major.Major} only receives security fixes ({major.Describe(now)}).", "Consider upgrading to a newer or LTS version.");
                break;

            case LifecyclePhase.EndOfLife:
                reporter.Warning($"Umbraco {major.Major} is end-of-life ({major.Describe(now)}).", "Upgrade to a supported version.");
                break;
        }
    }

    /// <summary>
    /// Writes the Cloud scaffold files and, for Git deployments, <c>.umbraco</c> into a new Umbraco project, adds the root ones to its solution
    /// (<c>{name}.slnx</c> at the repository root) as Solution Items, and warns when the scaffold wasn't verified for the major.
    /// </summary>
    /// <param name="repositoryRoot">The directory the solution is in.</param>
    /// <param name="projectPath">The full path of the project file.</param>
    /// <param name="major">The Umbraco major of the project.</param>
    /// <param name="gitDeployment">Whether the project is deployed with Git deployments (else Artifact deployments).</param>
    /// <param name="catalog">The Product catalogue, with the majors the scaffold was verified against.</param>
    /// <param name="filesWritten">The list the full paths of the files written are added to.</param>
    public void AddScaffold(string repositoryRoot, string projectPath, int major, bool gitDeployment, ProductCatalog catalog, List<string> filesWritten)
    {
        string projectDirectory = Path.GetDirectoryName(projectPath)!;
        string name = Path.GetFileNameWithoutExtension(projectPath);
        filesWritten.AddRange(CloudScaffold.Write(repositoryRoot, projectDirectory, name, major, gitDeployment));

        if (catalog.Cloud.VerifiedMajors.Contains(major) is false)
        {
            reporter.Warning($"The Cloud scaffold wasn't verified for Umbraco {major}; compare it with a new Cloud project of that version.");
        }

        // Umbraco Cloud builds a Git deployment from the project .umbraco points at (an Artifact deployment is already built)
        if (gitDeployment)
        {
            string dotUmbraco = Path.Combine(repositoryRoot, DotUmbracoFile.FileName);
            AtomicFile.WriteAllBytes(dotUmbraco, Encoding.UTF8.GetBytes(DotUmbracoFile.Create(Path.GetRelativePath(repositoryRoot, projectDirectory), Path.GetFileName(projectPath))));
            filesWritten.Add(dotUmbraco);
        }

        IReadOnlyList<string> rootFiles = GetRootFileNames(gitDeployment);
        if (rootFiles.Count > 0)
        {
            SolutionFile.AddSolutionItems(Path.Combine(repositoryRoot, $"{name}.slnx"), rootFiles);
        }
    }

    /// <summary>
    /// Sets the project's fixed <c>UserSecretsId</c> when there's an Umbraco Cloud connection, and pulls the configuration from Umbraco Cloud into its user
    /// secrets when the connection has a CI/CD API key. Call it before the build, which puts the <c>UserSecretsId</c> in the assembly the site reads it from.
    /// </summary>
    /// <param name="projectPath">The full path of the project file.</param>
    /// <param name="connection">The project ID and key resolved by <see cref="CloudConnector" />, or <c>null</c> when the project isn't connected.</param>
    /// <param name="pullRetryHint">The hint of the warning when the pull fails, or <c>null</c> for <see cref="LocalConfigurationPuller.PullRetryHint" />.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task<CloudSetUpOutcome> SetUpUserSecretsAsync(string projectPath, CloudConnection? connection, string? pullRetryHint, CancellationToken cancellationToken)
    {
        (LocalConfigurationPuller.SetUpResult? setUp, bool failed) = await TrySetUpUserSecretsAsync(projectPath, connection, pullRetryHint, cancellationToken);
        string? credentialsFile = connection is { SaveApiKey: true, ApiKey: not null } && failed is false
            ? new CloudCredentialsStore(environment.DataDirectory).PathFor(connection.ProjectId)
            : null;
        return new CloudSetUpOutcome(
            failed ? "failed" : setUp is null || setUp.Configuration == "skipped" ? "not-configured" : setUp.Configuration,
            setUp?.Environment,
            setUp?.Id.UserSecretsId,
            setUp?.Id.Changed ?? false,
            setUp?.CopiedValues ?? 0,
            setUp?.Id.PreviousId,
            credentialsFile);
    }

    /// <summary>
    /// Sets the project's fixed <c>UserSecretsId</c> for the connection's project, copying the developer's own values when another ID is replaced, and pulls into
    /// the user secrets of that ID when the connection has a key: the same steps as <c>umbraco cloud configuration connect</c>, and the key is saved only when the
    /// connection says so. A failure only warns, like a failed pull: the project is ready without it, and <c>umbraco cloud configuration connect</c> can set it up later.
    /// </summary>
    /// <returns>What was done, or <c>null</c> when there's no connection, or the set-up failed (<c>Failed</c>).</returns>
    private async Task<(LocalConfigurationPuller.SetUpResult? SetUp, bool Failed)> TrySetUpUserSecretsAsync(string projectPath, CloudConnection? connection, string? pullRetryHint, CancellationToken cancellationToken)
    {
        if (connection is null)
        {
            return (null, false);
        }

        try
        {
            return (await configurationPuller.SetUpAsync(
                connection.ProjectId,
                connection.ApiKey,
                projectPath,
                connection.SaveApiKey,
                pull: true,
                pullRetryHint,
                cancellationToken), false);
        }
        catch (Exception exception) when (exception is CliException or IOException or UnauthorizedAccessException)
        {
            // An invalid or symbolically linked project file, or one that can't be written (the messages name the file, never its content)
            reporter.Warning(
                $"The UserSecretsId wasn't set and the configuration wasn't pulled: {exception.Message}",
                "Fix it, then run 'umbraco cloud configuration connect' in the project's directory.");
            return (null, true);
        }
    }
}

/// <summary>
/// What <see cref="CloudReadiness.SetUpUserSecretsAsync"/> did.
/// </summary>
/// <param name="Configuration"><c>pulled</c>, <c>failed</c> or <c>not-configured</c>.</param>
/// <param name="ConfigurationEnvironment">The alias of the environment the configuration was pulled from (the API's default), when it was pulled and Umbraco Cloud says.</param>
/// <param name="UserSecretsId">The project's <c>UserSecretsId</c> when it was set (or already was the project's), as written in the project file; <c>null</c> without a project ID.</param>
/// <param name="CsprojUpdated">Whether the <c>UserSecretsId</c> was added to the project file or replaced in it.</param>
/// <param name="CopiedValues">The number of the developer's own values copied from the user secrets of the replaced <c>UserSecretsId</c>.</param>
/// <param name="PreviousUserSecretsId">The <c>UserSecretsId</c> that was replaced, if any.</param>
/// <param name="CredentialsFile">The CLI's credentials file the CI/CD API key was saved in; <c>null</c> when no key was saved.</param>
internal sealed record CloudSetUpOutcome(string Configuration, string? ConfigurationEnvironment, string? UserSecretsId, bool CsprojUpdated, int CopiedValues, string? PreviousUserSecretsId, string? CredentialsFile);
