using NuGet.Versioning;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.Cloud.Init;

/// <summary>
/// <c>umbraco cloud init</c>: creates a new Umbraco project, laid out like the Cloud scaffold, and makes it ready for Umbraco Cloud.
/// </summary>
internal sealed class CloudInitCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly CloudReadiness _readiness;
    private readonly UmbracoReleases _releases;
    private readonly UmbracoProjectCreator _creator;
    private readonly IPrompter _prompter;
    private readonly TimeProvider _timeProvider;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public CloudInitCommandHandler(
        IEnvironment environment,
        UmbracoReleases releases,
        CloudReadiness readiness,
        UmbracoProjectCreator creator,
        IPrompter prompter,
        TimeProvider timeProvider,
        IOutput output,
        IReporter reporter)
    {
        _environment = environment;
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

        string currentDirectory = _environment.CurrentDirectory;
        if (HasProjectFile(currentDirectory))
        {
            throw new UsageException(
                $"'{currentDirectory}' already contains an Umbraco project.",
                "Use umbraco cloud prepare to prepare it for Umbraco Cloud, or run umbraco cloud init in another directory.");
        }

        string name = settings.Name ?? (interactive
            ? await _prompter.AskAsync("There is no Umbraco project here. Name of the new Umbraco project:", CloudScaffold.DefaultName, cancellationToken)
            : throw new UsageException(
                $"No project file was found in '{currentDirectory}'.",
                "Use --name to name the new Umbraco project."));

        var filesWritten = new List<string>();
        string repositoryRoot = UmbracoProjectCreator.ValidateTarget(name, settings.ExcludeGitignore, settings.IsGitDeployment, currentDirectory);
        NuGetVersion cmsVersion = await ResolveNewVersionAsync(settings, interactive, cancellationToken);
        string projectPath = await _creator.CreateAsync(name, repositoryRoot, cmsVersion, settings.DevelopmentMode ?? "ide", settings.ExcludeGitignore, settings.IsGitDeployment, settings.TemplateOptions, catalog, filesWritten, cancellationToken);

        UmbracoMajor major = await _releases.GetMajorAsync(cmsVersion.Major, cancellationToken);
        var referenced = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        CloudSettingsOutcome settingsOutcome = await _readiness.AddPackagesAndSettingsAsync(projectPath, cmsVersion, catalog, settings.Add, referenced, interactive, filesWritten, cancellationToken);
        CloudFinishOutcome finish = await _readiness.FinishAsync(projectPath, repositoryRoot, settings.NoBuild, cancellationToken);
        var result = new CloudInitResult
        {
            Created = true,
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
