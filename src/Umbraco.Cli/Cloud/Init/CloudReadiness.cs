using NuGet.Versioning;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.Cloud.Init;

/// <summary>
/// The packages and settings, restore and build, and local development configuration that make an Umbraco project ready for Umbraco Cloud.
/// Shared by <c>umbraco cloud init</c> and <c>umbraco cloud prepare</c>.
/// </summary>
internal sealed class CloudReadiness(
    IDotnetCli dotnetCli,
    PackageVersionResolver versionResolver,
    LocalConfigurationPuller configurationPuller,
    IPrompter prompter,
    IEnvironment environment,
    TimeProvider timeProvider,
    IReporter reporter)
{
    public static void ValidateProductKeys(IReadOnlyList<string> keys, ProductCatalog catalog)
    {
        foreach (string key in keys)
        {
            ProductCatalog.Product? product = catalog.FindProduct(key);
            if (product is null || product.Required)
            {
                string available = string.Join(", ", catalog.Products.Where(candidate => candidate.Required is false).Select(candidate => candidate.Key));
                throw new UsageException($"'{key}' is not a Product that can be added.", $"Use --add with one of: {available}.");
            }
        }
    }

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
    /// Adds the Umbraco Cloud packages, the licence keys and <c>umbraco-cloud.json</c>.
    /// When no Products are requested and the run is interactive, asks which Products to add.
    /// </summary>
    public async Task<CloudSettingsOutcome> AddPackagesAndSettingsAsync(
        string projectPath,
        NuGetVersion cmsVersion,
        ProductCatalog catalog,
        IReadOnlyList<string> requestedProducts,
        IReadOnlyDictionary<string, string> referenced,
        bool interactive,
        List<string> filesWritten,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> selected = requestedProducts.Count > 0 || interactive is false
            ? requestedProducts
            : await SelectProductsAsync(catalog, referenced, cancellationToken);

        PackagePlan plan = PackagePlan.Create(catalog, selected, referenced);
        IReadOnlyList<CloudInitPackage> packageResults = await InstallPackagesAsync(plan, projectPath, cmsVersion, cancellationToken);

        string projectDirectory = Path.GetDirectoryName(projectPath)!;
        CloudProjectSettings.EnsureLicenses(
            projectDirectory,
            plan.PresentProducts.Select(product => product.LicenseKey).OfType<string>(),
            filesWritten);
        string identityState = CloudProjectSettings.EnsureUmbracoCloudJson(projectDirectory, filesWritten);
        return new CloudSettingsOutcome(packageResults, identityState);
    }

    /// <summary>
    /// Restores and builds the project, then pulls the configuration from Umbraco Cloud when the project ID and CI/CD API key are set.
    /// </summary>
    public async Task<CloudFinishOutcome> FinishAsync(string projectPath, string repositoryRoot, bool noBuild, CancellationToken cancellationToken)
    {
        bool built = await RestoreAndBuildAsync(projectPath, noBuild, cancellationToken);
        (string configuration, string? configurationEnvironment) = await PullConfigurationAsync(repositoryRoot, cancellationToken);
        return new CloudFinishOutcome(built, configuration, configurationEnvironment);
    }

    private async Task<IReadOnlyList<string>> SelectProductsAsync(ProductCatalog catalog, IReadOnlyDictionary<string, string> referenced, CancellationToken cancellationToken)
    {
        List<ProductCatalog.Product> optional = catalog.Products
            .Where(product => product.Required is false && product.Packages.All(referenced.ContainsKey) is false)
            .ToList();

        if (optional.Count == 0)
        {
            return [];
        }

        IReadOnlyList<string> labels = optional.Select(product => $"{product.Name} ({product.Key})").ToList();
        IReadOnlyList<string> selected = await prompter.SelectManyAsync("Which Umbraco Products should be added?", labels, cancellationToken);
        return optional.Where(product => selected.Contains($"{product.Name} ({product.Key})")).Select(product => product.Key).ToList();
    }

    private async Task<IReadOnlyList<CloudInitPackage>> InstallPackagesAsync(PackagePlan plan, string projectPath, NuGetVersion cmsVersion, CancellationToken cancellationToken)
    {
        var results = new List<CloudInitPackage>();

        // With central package management, 'dotnet package add' only writes the version to Directory.Packages.props when it restores:
        // with --no-restore it writes it on the PackageReference, which fails the restore with NU1008
        string[] restoreOption = UsesCentralPackageManagement(projectPath) ? [] : ["--no-restore"];
        foreach (PlannedPackage package in plan.Packages)
        {
            if (package.IsReferenced)
            {
                if (NuGetVersion.TryParse(package.ExistingVersion, out NuGetVersion? existing) && existing.Major != cmsVersion.Major)
                {
                    reporter.Warning($"{package.Id} {existing} doesn't match Umbraco {cmsVersion.Major}; Umbraco Cloud requires the same major.");
                }

                results.Add(new CloudInitPackage(package.Id, package.ExistingVersion, "referenced", package.Reason));
                continue;
            }

            NuGetVersion? version = await versionResolver.ResolveAsync(package.Id, cmsVersion, cancellationToken);
            if (version is null)
            {
                if (package.IsIntegration)
                {
                    reporter.Warning($"No version of {package.Id} is compatible with Umbraco {cmsVersion}, so it was skipped.");
                    results.Add(new CloudInitPackage(package.Id, null, "unavailable", package.Reason));
                    continue;
                }

                throw new UsageException($"No version of {package.Id} is compatible with Umbraco {cmsVersion}.");
            }

            reporter.Info($"Adding {package.Id} {version}.");

            await dotnetCli.RunAsync(
                ["package", "add", package.Id, "--version", version.ToNormalizedString(), "--project", projectPath, .. restoreOption],
                Path.GetDirectoryName(projectPath)!,
                cancellationToken);

            results.Add(new CloudInitPackage(package.Id, version.ToNormalizedString(), "added", package.Reason));
        }

        return results;
    }

    /// <summary>
    /// Checks whether a <c>Directory.Packages.props</c> applies to the project, as MSBuild finds it: in the project's directory or any directory above it.
    /// </summary>
    private static bool UsesCentralPackageManagement(string projectPath)
    {
        for (DirectoryInfo? directory = new FileInfo(projectPath).Directory; directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Directory.Packages.props")))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> RestoreAndBuildAsync(string projectPath, bool noBuild, CancellationToken cancellationToken)
    {
        string directory = Path.GetDirectoryName(projectPath)!;
        reporter.Info("Restoring the project.");
        await dotnetCli.RunAsync(["restore", projectPath], directory, cancellationToken);
        if (noBuild)
        {
            return false;
        }

        reporter.Info("Building the project.");
        await dotnetCli.RunAsync(["build", projectPath, "--no-restore"], directory, cancellationToken);
        return true;
    }

    /// <summary>
    /// Pulls the configuration from Umbraco Cloud when the project ID and CI/CD API key environment variables are set.
    /// A failure doesn't fail the command: the project is ready, and the values can be pulled later.
    /// </summary>
    /// <returns><c>pulled</c>, <c>failed</c> or <c>not-configured</c>, and the alias of the environment the configuration was pulled from (when it was pulled and Umbraco Cloud says).</returns>
    private async Task<(string Configuration, string? Environment)> PullConfigurationAsync(string repositoryRoot, CancellationToken cancellationToken)
    {
        string? projectId = environment.GetVariable(CloudCredentialsResolver.ProjectIdVariable);
        string? apiKey = environment.GetVariable(CloudCredentialsResolver.ApiKeyVariable);
        if (string.IsNullOrWhiteSpace(projectId) || string.IsNullOrWhiteSpace(apiKey))
        {
            return ("not-configured", null);
        }

        return await configurationPuller.TryPullAsync(new CloudCredentials(projectId.Trim(), apiKey.Trim()), repositoryRoot, cancellationToken);
    }
}

/// <summary>
/// What <see cref="CloudReadiness.AddPackagesAndSettingsAsync"/> did.
/// </summary>
/// <param name="Packages">The outcome per package.</param>
/// <param name="Identity">The state of the Umbraco ID values in <c>umbraco-cloud.json</c>.</param>
internal sealed record CloudSettingsOutcome(IReadOnlyList<CloudInitPackage> Packages, string Identity);

/// <summary>
/// What <see cref="CloudReadiness.FinishAsync"/> did.
/// </summary>
/// <param name="Built">Whether the project was built (not only restored).</param>
/// <param name="Configuration"><c>pulled</c>, <c>failed</c> or <c>not-configured</c>.</param>
/// <param name="ConfigurationEnvironment">The alias of the environment the configuration was pulled from (the API's default), when it was pulled and Umbraco Cloud says.</param>
internal sealed record CloudFinishOutcome(bool Built, string Configuration, string? ConfigurationEnvironment);
