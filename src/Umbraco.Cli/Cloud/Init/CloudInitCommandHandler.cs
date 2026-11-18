using NuGet.Versioning;
using Umbraco.Cli.Deploy.ProjectDetection;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.Cloud.Init;

/// <summary>
/// <c>umbraco cloud init</c>: prepares an Umbraco project for Umbraco Cloud, creating it first when asked.
/// </summary>
internal sealed class CloudInitCommandHandler
{
    private const string CoreCmsPackageId = "Umbraco.Cms.Core";

    private readonly IEnvironment _environment;
    private readonly IDotnetCli _dotnetCli;
    private readonly CloudReadiness _readiness;
    private readonly UmbracoReleases _releases;
    private readonly UmbracoProjectCreator _creator;
    private readonly IPrompter _prompter;
    private readonly TimeProvider _timeProvider;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public CloudInitCommandHandler(
        IEnvironment environment,
        IDotnetCli dotnetCli,
        UmbracoReleases releases,
        CloudReadiness readiness,
        UmbracoProjectCreator creator,
        IPrompter prompter,
        TimeProvider timeProvider,
        IOutput output,
        IReporter reporter)
    {
        _environment = environment;
        _dotnetCli = dotnetCli;
        _releases = releases;
        _readiness = readiness;
        _creator = creator;
        _prompter = prompter;
        _timeProvider = timeProvider;
        _output = output;
        _reporter = reporter;
    }

    public async Task<int> HandleAsync(CloudInitSettings settings, CancellationToken cancellationToken)
    {
        bool interactive = settings.NonInteractive is false && _environment.IsInputRedirected is false && _environment.IsErrorRedirected is false;
        ProductCatalog catalog = ProductCatalog.LoadEmbedded();
        CloudReadiness.ValidateProductKeys(settings.Add, catalog);

        string? name = settings.Name;
        if (name is null && settings.Project is null && HasProjectFile(_environment.CurrentDirectory) is false)
        {
            name = interactive
                ? await _prompter.AskAsync("There is no Umbraco project here. Name of the new Umbraco project:", CloudScaffold.DefaultName, cancellationToken)
                : throw new UsageException(
                    $"No project file was found in '{_environment.CurrentDirectory}'.",
                    "Use --name to create a new Umbraco project, or --project to prepare an existing one.");
        }

        bool create = name is not null;
        if (create is false && (settings.Version is not null || settings.Output is not null || settings.DevelopmentMode is not null || settings.ExcludeGitignore || settings.AllowEndOfLife || settings.TemplateOptions.Count > 0))
        {
            throw new UsageException("--version, --output, --development-mode, --exclude-gitignore, --allow-end-of-life and template options only apply when creating a new Umbraco project with --name.");
        }

        if (create && settings.Project is not null)
        {
            throw new UsageException("Use either --name (to create a new Umbraco project) or --project (to prepare an existing one), not both.");
        }

        var filesWritten = new List<string>();
        string projectPath;
        NuGetVersion cmsVersion;
        IReadOnlyDictionary<string, string> referenced;
        string repositoryRoot;
        if (create)
        {
            repositoryRoot = UmbracoProjectCreator.ValidateTarget(name!, settings.Output, settings.ExcludeGitignore, settings.IsGitDeployment, _environment.CurrentDirectory);
            cmsVersion = await ResolveNewVersionAsync(settings, interactive, cancellationToken);
            projectPath = await _creator.CreateAsync(name!, repositoryRoot, cmsVersion, settings.DevelopmentMode ?? "ide", settings.ExcludeGitignore, settings.IsGitDeployment, settings.TemplateOptions, catalog, filesWritten, cancellationToken);
            referenced = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            projectPath = ProjectLocator.Locate(settings.Project, _environment.CurrentDirectory);
            string sdkVersion = await _dotnetCli.GetSdkVersionAsync(Path.GetDirectoryName(projectPath)!, cancellationToken);
            DeployPackageDetector.EnsureSupportedSdk(sdkVersion);

            PackageList packages = PackageList.Parse(await _dotnetCli.ListPackagesAsync(projectPath, interactive, cancellationToken));
            cmsVersion = GetCmsVersion(packages, projectPath);
            referenced = packages.TopLevel;
            repositoryRoot = DotUmbracoFile.FindRoot(Path.GetDirectoryName(projectPath)!);
        }

        UmbracoMajor major = await _releases.GetMajorAsync(cmsVersion.Major, cancellationToken);
        if (create is false)
        {
            _readiness.WarnAboutLifecycle(major);
        }

        CloudSettingsOutcome settingsOutcome = await _readiness.AddPackagesAndSettingsAsync(projectPath, cmsVersion, catalog, settings.Add, referenced, interactive, filesWritten, cancellationToken);
        if (create is false && settings.IsGitDeployment && DotUmbracoFile.Ensure(projectPath, message => _reporter.Warning(message)) is string dotUmbraco)
        {
            filesWritten.Add(dotUmbraco);
        }

        if (create is false)
        {
            IReadOnlyList<string> missing = GitignoreHints.GetMissing(repositoryRoot);
            if (missing.Count > 0)
            {
                _reporter.Info($"hint: The Cloud scaffold's .gitignore also ignores {string.Join(", ", missing)}; consider adding them to {Path.Combine(repositoryRoot, ".gitignore")}.");
            }
        }

        CloudFinishOutcome finish = await _readiness.FinishAsync(projectPath, repositoryRoot, settings.NoBuild, cancellationToken);
        var result = new CloudInitResult
        {
            Created = create,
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

    private static bool HasProjectFile(string directory) => Directory.EnumerateFiles(directory, "*.csproj").Any();

    private static NuGetVersion GetCmsVersion(PackageList packages, string projectPath)
    {
        if (packages.All.TryGetValue(CoreCmsPackageId, out string? version) is false || NuGetVersion.TryParse(version, out NuGetVersion? cmsVersion) is false)
        {
            throw new UsageException($"'{Path.GetFileName(projectPath)}' is not an Umbraco project: it doesn't reference {CoreCmsPackageId}.");
        }

        if (cmsVersion.Major < UmbracoMajor.FirstSupportedMajor)
        {
            throw new UsageException(
                $"'{Path.GetFileName(projectPath)}' uses Umbraco {cmsVersion}, but umbraco cloud init supports Umbraco {UmbracoMajor.FirstSupportedMajor} and later.",
                $"Upgrade the Umbraco project to Umbraco {UmbracoMajor.FirstSupportedMajor} or later first.");
        }

        return cmsVersion;
    }

    private async Task<NuGetVersion> ResolveNewVersionAsync(CloudInitSettings settings, bool interactive, CancellationToken cancellationToken)
    {
        IReadOnlyList<NuGetVersion> versions = await _releases.GetTemplateVersionsAsync(cancellationToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        NuGetVersion version;
        if (settings.Version is null && interactive)
        {
            var choices = new List<(string Label, NuGetVersion Version)>();
            foreach (IGrouping<int, NuGetVersion> group in versions.Where(candidate => candidate.IsPrerelease is false).GroupBy(candidate => candidate.Major).OrderByDescending(group => group.Key))
            {
                UmbracoMajor candidateMajor = await _releases.GetMajorAsync(group.Key, cancellationToken);
                if (candidateMajor.GetPhase(now) != LifecyclePhase.EndOfLife)
                {
                    NuGetVersion newest = group.Max()!;
                    choices.Add(($"Umbraco {newest} ({candidateMajor.Describe(now)})", newest));
                }
            }

            if (choices.Count == 0)
            {
                throw new CliException("No supported Umbraco version was found on NuGet.");
            }

            string selected = await _prompter.SelectAsync("Which Umbraco version?", choices.Select(choice => choice.Label).ToList(), cancellationToken);
            version = choices.First(choice => choice.Label == selected).Version;
        }
        else
        {
            version = UmbracoReleases.Resolve(settings.Version ?? "latest", versions);
        }

        UmbracoMajor major = await _releases.GetMajorAsync(version.Major, cancellationToken);
        LifecyclePhase phase = major.GetPhase(now);
        if (phase == LifecyclePhase.EndOfLife && settings.AllowEndOfLife is false)
        {
            throw new UsageException(
                $"Umbraco {version.Major} is end-of-life ({major.Describe(now)}).",
                "Choose a supported version, or use --allow-end-of-life.");
        }

        _readiness.WarnAboutLifecycle(major);
        NuGetVersion? newestStable = versions.Where(candidate => candidate.IsPrerelease is false && candidate.Major == version.Major).Max();
        if (version.IsPrerelease && newestStable is not null && newestStable > version)
        {
            _reporter.Warning($"Umbraco {version} is a prerelease, but {newestStable} is already released.");
        }

        return version;
    }
}
