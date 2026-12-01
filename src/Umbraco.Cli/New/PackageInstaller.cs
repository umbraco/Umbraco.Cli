using NuGet.Versioning;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.New;

/// <summary>
/// Adds the planned packages to an Umbraco project, and restores and builds it.
/// </summary>
internal sealed class PackageInstaller(IDotnetCli dotnetCli, PackageVersionResolver versionResolver, IReporter reporter)
{
    public async Task<IReadOnlyList<PackageOutcome>> InstallAsync(PackagePlan plan, string projectPath, NuGetVersion cmsVersion, CancellationToken cancellationToken)
    {
        var results = new List<PackageOutcome>();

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

                results.Add(new PackageOutcome(package.Id, package.ExistingVersion, "referenced", package.Reason));
                continue;
            }

            NuGetVersion? version = await versionResolver.ResolveAsync(package.Id, cmsVersion, cancellationToken);
            if (version is null)
            {
                if (package.IsIntegration)
                {
                    reporter.Warning($"No version of {package.Id} is compatible with Umbraco {cmsVersion}, so it was skipped.");
                    results.Add(new PackageOutcome(package.Id, null, "unavailable", package.Reason));
                    continue;
                }

                throw new UsageException($"No version of {package.Id} is compatible with Umbraco {cmsVersion}.");
            }

            reporter.Info($"Adding {package.Id} {version}.");

            await dotnetCli.RunAsync(
                ["package", "add", package.Id, "--version", version.ToNormalizedString(), "--project", projectPath, .. restoreOption],
                Path.GetDirectoryName(projectPath)!,
                cancellationToken);

            results.Add(new PackageOutcome(package.Id, version.ToNormalizedString(), "added", package.Reason));
        }

        return results;
    }

    public async Task<bool> RestoreAndBuildAsync(string projectPath, bool noBuild, CancellationToken cancellationToken)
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
}
