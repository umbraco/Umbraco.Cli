using NuGet.Versioning;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Cloud.Credentials;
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
    /// Sets the project's fixed <c>UserSecretsId</c> when the project ID environment variable is set, and pulls the configuration from Umbraco Cloud into its user
    /// secrets when the CI/CD API key environment variable is set too, then restores and builds the project. The credentials are never saved.
    /// </summary>
    public async Task<CloudFinishOutcome> FinishAsync(string projectPath, bool noBuild, CancellationToken cancellationToken)
    {
        // Before the build, which puts the UserSecretsId in the assembly the site reads it from
        (LocalConfigurationPuller.SetUpResult? setUp, bool failed) = await SetUpUserSecretsAsync(projectPath, cancellationToken);
        bool built = await RestoreAndBuildAsync(projectPath, noBuild, cancellationToken);
        return new CloudFinishOutcome(
            built,
            failed ? "failed" : setUp is null || setUp.Configuration == "skipped" ? "not-configured" : setUp.Configuration,
            setUp?.Environment,
            setUp?.Id.UserSecretsId,
            setUp?.Id.Changed ?? false,
            setUp?.CopiedValues ?? 0,
            setUp?.Id.PreviousId);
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
    /// Sets the project's fixed <c>UserSecretsId</c> when the project ID environment variable is set to a project ID, copying the developer's own values when
    /// another ID is replaced, and pulls into the user secrets of that ID when the CI/CD API key environment variable is set too: the same steps as
    /// <c>umbraco cloud configuration init</c>, except that the project ID and key are only read from the process environment here (see ADR 0009), and never saved.
    /// A failure only warns, like a failed pull: the project is ready without it, and <c>umbraco cloud configuration init</c> can set it up later.
    /// </summary>
    /// <returns>What was done, or <c>null</c> when the project ID variable isn't set or isn't a project ID, or the set-up failed (<c>Failed</c>).</returns>
    private async Task<(LocalConfigurationPuller.SetUpResult? SetUp, bool Failed)> SetUpUserSecretsAsync(string projectPath, CancellationToken cancellationToken)
    {
        string? projectId = environment.GetVariable(CloudCredentialsResolver.ProjectIdVariable);
        if (string.IsNullOrWhiteSpace(projectId))
        {
            return (null, false);
        }

        try
        {
            projectId = ProjectIds.Normalize(projectId);
        }
        catch (UsageException exception)
        {
            reporter.Warning($"{CloudCredentialsResolver.ProjectIdVariable}: {exception.Message} The UserSecretsId wasn't set and the configuration wasn't pulled.", exception.Hint);
            return (null, false);
        }

        string? apiKey = environment.GetVariable(CloudCredentialsResolver.ApiKeyVariable);
        try
        {
            return (await configurationPuller.SetUpAsync(
                projectId,
                string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim(),
                projectPath,
                saveApiKey: false,
                pull: true,
                cancellationToken), false);
        }
        catch (Exception exception) when (exception is CliException or IOException or UnauthorizedAccessException)
        {
            // An invalid or symbolically linked project file, or one that can't be written (the messages name the file, never its content)
            reporter.Warning(
                $"The UserSecretsId wasn't set and the configuration wasn't pulled: {exception.Message}",
                "Fix it, then run 'umbraco cloud configuration init' in the project's directory.");
            return (null, true);
        }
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
/// <param name="UserSecretsId">The project's <c>UserSecretsId</c> when it was set (or already was the project's), as written in the project file; <c>null</c> without a project ID.</param>
/// <param name="CsprojUpdated">Whether the <c>UserSecretsId</c> was added to the project file or replaced in it.</param>
/// <param name="CopiedValues">The number of the developer's own values copied from the user secrets of the replaced <c>UserSecretsId</c>.</param>
/// <param name="PreviousUserSecretsId">The <c>UserSecretsId</c> that was replaced, if any.</param>
internal sealed record CloudFinishOutcome(bool Built, string Configuration, string? ConfigurationEnvironment, string? UserSecretsId, bool CsprojUpdated, int CopiedValues, string? PreviousUserSecretsId);
