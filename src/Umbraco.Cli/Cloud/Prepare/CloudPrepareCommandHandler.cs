using NuGet.Versioning;
using Umbraco.Cli.Cloud.Init;
using Umbraco.Cli.Deploy.ProjectDetection;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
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
    private readonly UmbracoReleases _releases;
    private readonly TimeProvider _timeProvider;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public CloudPrepareCommandHandler(
        IEnvironment environment,
        IDotnetCli dotnetCli,
        UmbracoReleases releases,
        CloudReadiness readiness,
        TimeProvider timeProvider,
        IOutput output,
        IReporter reporter)
    {
        _environment = environment;
        _dotnetCli = dotnetCli;
        _releases = releases;
        _readiness = readiness;
        _timeProvider = timeProvider;
        _output = output;
        _reporter = reporter;
    }

    public async Task<int> HandleAsync(CloudPrepareSettings settings, CancellationToken cancellationToken)
    {
        bool interactive = settings.NonInteractive is false && _environment.IsInputRedirected is false && _environment.IsErrorRedirected is false;
        ProductCatalog catalog = ProductCatalog.LoadEmbedded();
        CloudReadiness.ValidateProductKeys(settings.Add, catalog);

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
        CloudSettingsOutcome settingsOutcome = await _readiness.AddPackagesAndSettingsAsync(projectPath, cmsVersion, catalog, settings.Add, referenced, interactive, filesWritten, cancellationToken);
        if (settings.IsGitDeployment && DotUmbracoFile.Ensure(projectPath, message => _reporter.Warning(message)) is string dotUmbraco)
        {
            filesWritten.Add(dotUmbraco);
        }

        IReadOnlyList<string> missing = GitignoreHints.GetMissing(repositoryRoot);
        if (missing.Count > 0)
        {
            _reporter.Info($"hint: The Cloud scaffold's .gitignore also ignores {string.Join(", ", missing)}; consider adding them to {Path.Combine(repositoryRoot, ".gitignore")}.");
        }

        CloudFinishOutcome finish = await _readiness.FinishAsync(projectPath, repositoryRoot, settings.NoBuild, cancellationToken);
        var result = new CloudInitResult
        {
            Created = false,
            DeploymentType = settings.DeploymentType,
            RepositoryRoot = repositoryRoot,
            ProjectPath = projectPath,
            CmsVersion = cmsVersion.ToNormalizedString(),
            ReleaseType = major.ReleaseType == ReleaseType.Lts ? "LTS" : "STS",
            LifecyclePhase = CloudInitText.FormatPhase(major.GetPhase(_timeProvider.GetUtcNow())),
            Packages = settingsOutcome.Packages,
            FilesWritten = filesWritten.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Identity = settingsOutcome.Identity,
            Built = finish.Built,
            Secrets = finish.Secrets,
        };

        _output.Write(result, CliJsonContext.Default.CloudInitResult, _ => CloudInitText.Format(result));
        return ExitCodes.Success;
    }

    private string LocateProject(string? project)
    {
        try
        {
            return ProjectLocator.Locate(project, _environment.CurrentDirectory);
        }
        catch (UsageException exception) when (exception.Message.StartsWith("No project file was found", StringComparison.Ordinal))
        {
            throw new UsageException(
                exception.Message,
                "Run it in the Umbraco project's directory, or point to its .csproj with --project. To create a new Umbraco project, use umbraco cloud init --name <name>.");
        }
    }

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
