using NuGet.Versioning;
using Umbraco.Cli.Cloud.Readiness;
using Umbraco.Cli.New;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.Cloud.Init;

/// <summary>
/// The result of <c>umbraco cloud init</c> and <c>umbraco cloud prepare</c>, as written with <c>--output json</c> (a public contract: don't rename properties).
/// </summary>
internal sealed record CloudInitResult
{
    /// <summary>
    /// Builds the result of either command from what the shared <see cref="CloudReadiness" /> steps did: <c>setUp</c> is what
    /// <see cref="CloudReadiness.SetUpUserSecretsAsync" /> did (<c>null</c> when it didn't run), and <c>built</c> whether the project was built (not only restored).
    /// </summary>
    public static CloudInitResult Create(
        bool created,
        string deploymentType,
        string repositoryRoot,
        string projectPath,
        NuGetVersion cmsVersion,
        UmbracoMajor major,
        DateTimeOffset now,
        IReadOnlyList<PackageOutcome> packages,
        CloudSetUpOutcome? setUp,
        bool built,
        IEnumerable<string> filesWritten)
        => new()
        {
            Created = created,
            DeploymentType = deploymentType,
            RepositoryRoot = repositoryRoot,
            ProjectPath = projectPath,
            CmsVersion = cmsVersion.ToNormalizedString(),
            ReleaseType = major.ReleaseType == Releases.ReleaseType.Lts ? "LTS" : "STS",
            LifecyclePhase = CloudInitText.FormatPhase(major.GetPhase(now)),
            Packages = packages,
            FilesWritten = filesWritten.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Built = built,
            Configuration = setUp?.Configuration ?? "not-configured",
            ConfigurationEnvironment = setUp?.ConfigurationEnvironment,
            UserSecretsId = setUp?.UserSecretsId,
            CsprojUpdated = setUp?.CsprojUpdated ?? false,
            CopiedValues = setUp?.CopiedValues ?? 0,
        };

    public required bool Created { get; init; }

    /// <summary>
    /// Gets <c>artifact</c> or <c>git</c>.
    /// </summary>
    public required string DeploymentType { get; init; }

    public required string RepositoryRoot { get; init; }

    public required string ProjectPath { get; init; }

    public required string CmsVersion { get; init; }

    /// <summary>
    /// Gets <c>LTS</c> or <c>STS</c>.
    /// </summary>
    public required string ReleaseType { get; init; }

    /// <summary>
    /// Gets <c>prerelease</c>, <c>active</c>, <c>support</c>, <c>security</c> or <c>end-of-life</c>.
    /// </summary>
    public required string LifecyclePhase { get; init; }

    public required IReadOnlyList<PackageOutcome> Packages { get; init; }

    public required IReadOnlyList<string> FilesWritten { get; init; }

    public required bool Built { get; init; }

    /// <summary>
    /// Gets whether the configuration was pulled from Umbraco Cloud into the user secrets: <c>pulled</c>, <c>failed</c>, or <c>not-configured</c>
    /// (the project ID or CI/CD API key environment variable isn't set, or the project ID isn't one).
    /// </summary>
    public required string Configuration { get; init; }

    /// <summary>
    /// Gets the alias of the environment the configuration was pulled from (the API's default), or <see langword="null" /> when it wasn't pulled or Umbraco Cloud doesn't say.
    /// </summary>
    public string? ConfigurationEnvironment { get; init; }

    /// <summary>
    /// Gets the project's <c>UserSecretsId</c> (<c>umbraco-cloud-{projectId}</c>, as written in the project file), or <see langword="null" /> when it wasn't set
    /// because the project ID environment variable isn't set to a project ID.
    /// </summary>
    public string? UserSecretsId { get; init; }

    /// <summary>
    /// Gets a value indicating whether the <c>UserSecretsId</c> was added to the project file or replaced in it (the change should be committed).
    /// </summary>
    public required bool CsprojUpdated { get; init; }

    /// <summary>
    /// Gets the number of the developer's own values copied from the user secrets of the <c>UserSecretsId</c> that was replaced.
    /// </summary>
    public required int CopiedValues { get; init; }
}
