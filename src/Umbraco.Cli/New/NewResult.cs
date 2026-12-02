using NuGet.Versioning;
using Umbraco.Cli.Cloud.Readiness;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.New;

/// <summary>
/// The result of <c>umbraco new</c> and <c>umbraco cloud prepare</c>, as written with <c>--output json</c> (a public contract: don't rename properties).
/// The Umbraco Cloud properties are <see langword="null" /> (left out of the JSON) for a project that isn't for Umbraco Cloud.
/// </summary>
internal sealed record NewResult
{
    /// <summary>
    /// Builds the result of either command from what the shared <see cref="CloudReadiness" /> steps did: <c>cloud</c> whether the project is for Umbraco Cloud,
    /// <c>setUp</c> what <see cref="CloudReadiness.SetUpUserSecretsAsync" /> did (<c>null</c> when it didn't run), and <c>built</c> whether the project was built
    /// (not only restored).
    /// </summary>
    public static NewResult Create(
        bool created,
        bool cloud,
        string? deploymentType,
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
            Cloud = cloud,
            DeploymentType = cloud ? deploymentType : null,
            RepositoryRoot = repositoryRoot,
            ProjectPath = projectPath,
            CmsVersion = cmsVersion.ToNormalizedString(),
            ReleaseType = major.ReleaseType == Releases.ReleaseType.Lts ? "LTS" : "STS",
            LifecyclePhase = NewText.FormatPhase(major.GetPhase(now)),
            Packages = packages,
            FilesWritten = filesWritten.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Built = built,
            Configuration = cloud ? setUp?.Configuration ?? "not-configured" : null,
            ConfigurationEnvironment = cloud ? setUp?.ConfigurationEnvironment : null,
            UserSecretsId = cloud ? setUp?.UserSecretsId : null,
            CsprojUpdated = cloud ? setUp?.CsprojUpdated ?? false : null,
            CopiedValues = cloud ? setUp?.CopiedValues ?? 0 : null,
            CredentialsFile = cloud ? setUp?.CredentialsFile : null,
        };

    public required bool Created { get; init; }

    /// <summary>
    /// Gets a value indicating whether the Umbraco project is for Umbraco Cloud.
    /// </summary>
    public required bool Cloud { get; init; }

    /// <summary>
    /// Gets <c>artifact</c> or <c>git</c>, or <see langword="null" /> without Umbraco Cloud.
    /// </summary>
    public string? DeploymentType { get; init; }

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
    /// (there is no Umbraco Cloud connection: no project ID, or it was rejected; also a project ID without a key, as without prompts, where <c>userSecretsId</c> is set); <see langword="null" /> without Umbraco Cloud.
    /// </summary>
    public string? Configuration { get; init; }

    /// <summary>
    /// Gets the alias of the environment the configuration was pulled from (the API's default), or <see langword="null" /> when it wasn't pulled or Umbraco Cloud doesn't say.
    /// </summary>
    public string? ConfigurationEnvironment { get; init; }

    /// <summary>
    /// Gets the project's <c>UserSecretsId</c> (<c>umbraco-cloud-{projectId}</c>, as written in the project file), or <see langword="null" /> when it wasn't set
    /// because the project ID environment variable isn't set to a project ID, or without Umbraco Cloud.
    /// </summary>
    public string? UserSecretsId { get; init; }

    /// <summary>
    /// Gets a value indicating whether the <c>UserSecretsId</c> was added to the project file or replaced in it (the change should be committed);
    /// <see langword="null" /> without Umbraco Cloud.
    /// </summary>
    public bool? CsprojUpdated { get; init; }

    /// <summary>
    /// Gets the number of the developer's own values copied from the user secrets of the <c>UserSecretsId</c> that was replaced; <see langword="null" /> without Umbraco Cloud.
    /// </summary>
    public int? CopiedValues { get; init; }

    /// <summary>
    /// Gets the CLI's credentials file the CI/CD API key is saved in, or <see langword="null" /> when no key was saved, or without Umbraco Cloud.
    /// </summary>
    public string? CredentialsFile { get; init; }
}
