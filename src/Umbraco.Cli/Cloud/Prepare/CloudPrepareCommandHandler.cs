using NuGet.Versioning;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Cloud.Readiness;
using Umbraco.Cli.Deploy.ProjectDetection;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.New;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.Cloud.Prepare;

/// <summary>
/// <c>umbraco cloud prepare</c>: prepares an existing Umbraco project for Umbraco Cloud.
/// </summary>
internal sealed class CloudPrepareCommandHandler
{
    private const string CoreCmsPackageId = "Umbraco.Cms.Core";

    private readonly IEnvironment _environment;
    private readonly IDotnetCli _dotnetCli;
    private readonly CloudReadiness _readiness;
    private readonly CloudConnector _connector;
    private readonly PackageInstaller _packageInstaller;
    private readonly ProductPrompt _productPrompt;
    private readonly UmbracoReleases _releases;
    private readonly TimeProvider _timeProvider;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public CloudPrepareCommandHandler(
        IEnvironment environment,
        IDotnetCli dotnetCli,
        UmbracoReleases releases,
        CloudReadiness readiness,
        CloudConnector connector,
        PackageInstaller packageInstaller,
        ProductPrompt productPrompt,
        TimeProvider timeProvider,
        IOutput output,
        IReporter reporter)
    {
        _environment = environment;
        _dotnetCli = dotnetCli;
        _releases = releases;
        _readiness = readiness;
        _connector = connector;
        _packageInstaller = packageInstaller;
        _productPrompt = productPrompt;
        _timeProvider = timeProvider;
        _output = output;
        _reporter = reporter;
    }

    public async Task<int> HandleAsync(CloudPrepareSettings settings, CancellationToken cancellationToken)
    {
        bool interactive = settings.NonInteractive is false && _environment.IsInputRedirected is false && _environment.IsErrorRedirected is false;
        ProductCatalog catalog = ProductCatalog.LoadEmbedded();
        catalog.ValidateAddKeys(settings.Add);

        string projectPath = LocateProject(settings.Project);
        string sdkVersion = await _dotnetCli.GetSdkVersionAsync(Path.GetDirectoryName(projectPath)!, cancellationToken);
        DeployPackageDetector.EnsureSupportedSdk(sdkVersion);

        PackageList packages = PackageList.Parse(await _dotnetCli.ListPackagesAsync(projectPath, interactive, cancellationToken));
        NuGetVersion cmsVersion = GetCmsVersion(packages, projectPath);
        IReadOnlyDictionary<string, string> referenced = packages.TopLevel;
        string repositoryRoot = DotUmbracoFile.FindRoot(Path.GetDirectoryName(projectPath)!);

        UmbracoMajor major = await _releases.GetMajorAsync(cmsVersion.Major, cancellationToken);
        _readiness.WarnAboutLifecycle(major);

        var filesWritten = new List<string>();
        // Only the Products the project doesn't have yet are offered
        IReadOnlyList<string> selected = settings.Add.Count > 0 || interactive is false
            ? settings.Add
            : await _productPrompt.SelectAsync(catalog.GetAddable(cloud: true, existingProject: true).Where(product => product.GetPackages(cloud: true).All(referenced.ContainsKey) is false).ToList(), cancellationToken);
        PackagePlan plan = PackagePlan.Create(catalog, cloud: true, selected, referenced, existingProject: true);
        IReadOnlyList<PackageOutcome> packageResults = await _packageInstaller.ResolveAsync(plan, cmsVersion, cancellationToken);
        await _packageInstaller.InstallAsync(packageResults, projectPath, cancellationToken);
        bool dotUmbracoLeftUnchanged = false;
        if (settings.IsGitDeployment)
        {
            // Ensure only warns when it leaves an existing .umbraco file that points at another project
            string? dotUmbraco = DotUmbracoFile.Ensure(projectPath, message =>
            {
                _reporter.Warning(message);
                dotUmbracoLeftUnchanged = true;
            });
            if (dotUmbraco is not null)
            {
                filesWritten.Add(dotUmbraco);
            }
        }

        IReadOnlyList<string> missing = GitignoreHints.GetMissing(repositoryRoot);
        if (missing.Count > 0)
        {
            _reporter.Info($"hint: The Cloud scaffold's .gitignore also ignores {string.Join(", ", missing)}; consider adding them to {Path.Combine(repositoryRoot, ".gitignore")}.");
        }

        // Before the build, which puts the UserSecretsId in the assembly the site reads it from
        CloudConnection? connection = await _connector.ConnectAsync(null, interactive: false, cancellationToken);
        CloudSetUpOutcome setUp = await _readiness.SetUpUserSecretsAsync(projectPath, connection, pullRetryHint: null, cancellationToken);
        bool built = await _packageInstaller.RestoreAndBuildAsync(projectPath, settings.NoBuild, cancellationToken);
        var result = NewResult.Create(created: false, cloud: true, settings.DeploymentType, repositoryRoot, projectPath, cmsVersion, major, _timeProvider.GetUtcNow(), packageResults, setUp, built, filesWritten);

        foreach (string file in result.FilesWritten)
        {
            _reporter.Verbose($"Wrote {Path.GetRelativePath(_environment.CurrentDirectory, file)}");
        }

        _output.Write(result, CliJsonContext.Default.NewResult, _ => NewText.Format(result, plan.Products, _environment.CurrentDirectory, setUp.PreviousUserSecretsId, dotUmbracoLeftUnchanged));
        return ExitCodes.Success;
    }

    private string LocateProject(string? project)
        => ProjectLocator.Locate(
            project,
            _environment.CurrentDirectory,
            noProjectHint: "Run it in the Umbraco project's directory, or point to its .csproj with --project. To create a new Umbraco project, use umbraco new --name <name>.");

    private static NuGetVersion GetCmsVersion(PackageList packages, string projectPath)
    {
        if (packages.All.TryGetValue(CoreCmsPackageId, out string? version) is false || NuGetVersion.TryParse(version, out NuGetVersion? cmsVersion) is false)
        {
            throw new UsageException($"'{Path.GetFileName(projectPath)}' is not an Umbraco project: it doesn't reference {CoreCmsPackageId}.");
        }

        if (cmsVersion.Major < UmbracoMajor.FirstSupportedMajor)
        {
            throw new UsageException(
                $"'{Path.GetFileName(projectPath)}' uses Umbraco {cmsVersion}, but umbraco cloud prepare supports Umbraco {UmbracoMajor.FirstSupportedMajor} and later.",
                $"Upgrade the Umbraco project to Umbraco {UmbracoMajor.FirstSupportedMajor} or later first.");
        }

        return cmsVersion;
    }
}
