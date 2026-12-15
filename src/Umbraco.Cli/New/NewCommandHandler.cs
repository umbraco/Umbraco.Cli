using NuGet.Versioning;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Readiness;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.New;

/// <summary>
/// <c>umbraco new</c>: creates a new Umbraco project, laid out like the Cloud scaffold, and optionally makes it ready for Umbraco Cloud.
/// </summary>
internal sealed class NewCommandHandler
{
    private const string NoProductsKey = "none";

    private const string DirectoryQuestion = "Where should the new Umbraco project be created?";

    private const string CurrentDirectoryChoice = "In the current directory";

    private readonly IEnvironment _environment;
    private readonly CloudReadiness _readiness;
    private readonly CloudConnector _connector;
    private readonly UmbracoReleases _releases;
    private readonly UmbracoProjectCreator _creator;
    private readonly PackageInstaller _packageInstaller;
    private readonly ProductPrompt _productPrompt;
    private readonly IPrompter _prompter;
    private readonly TimeProvider _timeProvider;
    private readonly IOutput _output;
    private readonly IReporter _reporter;

    public NewCommandHandler(
        IEnvironment environment,
        UmbracoReleases releases,
        CloudReadiness readiness,
        CloudConnector connector,
        UmbracoProjectCreator creator,
        PackageInstaller packageInstaller,
        ProductPrompt productPrompt,
        IPrompter prompter,
        TimeProvider timeProvider,
        IOutput output,
        IReporter reporter)
    {
        _environment = environment;
        _releases = releases;
        _readiness = readiness;
        _connector = connector;
        _creator = creator;
        _packageInstaller = packageInstaller;
        _productPrompt = productPrompt;
        _prompter = prompter;
        _timeProvider = timeProvider;
        _output = output;
        _reporter = reporter;
    }

    public async Task<int> HandleAsync(NewSettings settings, CancellationToken cancellationToken)
    {
        bool interactive = settings.NonInteractive is false && _environment.IsInputRedirected is false && _environment.IsErrorRedirected is false;
        ProductCatalog catalog = ProductCatalog.LoadEmbedded();
        bool noProducts = settings.Add.Any(IsNoProducts);
        if (noProducts && settings.Add.Any(key => IsNoProducts(key) is false))
        {
            throw new UsageException("--add none can't be combined with other products.");
        }

        catalog.ValidateAddKeys(settings.Add.Where(key => IsNoProducts(key) is false).ToList());

        // A usage error before any prompt
        string? projectId = settings.ProjectId is null ? null : ProjectIds.Normalize(settings.ProjectId);

        string currentDirectory = _environment.CurrentDirectory;
        // Before any prompt: the directory given, or else the current one (which is also the first choice of the directory question)
        string? directoryOption = settings.Directory is null ? null : ResolveDirectory(settings.Directory, currentDirectory);
        EnsureCanCreateIn(directoryOption ?? currentDirectory, currentDirectory);

        string name = settings.Name ?? (interactive
            ? await _prompter.AskAsync("There is no Umbraco project here. Name of the new Umbraco project:", CloudScaffold.DefaultName, cancellationToken)
            : throw new UsageException(
                "The new Umbraco project needs a name.",
                "Use --name to name the new Umbraco project."));

        // Before the directory question, which offers a new directory with this name
        UmbracoProjectCreator.ValidateName(name);
        string repositoryRoot = directoryOption ?? (interactive ? await AskDirectoryAsync(name, currentDirectory, cancellationToken) : currentDirectory);
        EnsureCanCreateIn(repositoryRoot, currentDirectory);

        // Before the other prompts: a Git deployment needs --deployment-type, which implies Umbraco Cloud, so its root files are known already
        UmbracoProjectCreator.ValidateTarget(name, settings.ExcludeGitignore, CloudReadiness.GetRootFileNames(settings.IsGitDeployment), repositoryRoot);
        NuGetVersion cmsVersion = await ResolveNewVersionAsync(settings, interactive, cancellationToken);

        // --deployment-type and --project-id imply Umbraco Cloud (the parser refuses them with --cloud false)
        bool cloud = settings.Cloud ?? (settings.DeploymentType is not null
            || projectId is not null
            || (interactive && await _prompter.ConfirmAsync("Will it be hosted on Umbraco Cloud?", defaultValue: true, cancellationToken)));

        // Before the Products and before anything is written: the project ID and key are asked for, and checked with Umbraco Cloud, while cancelling still writes nothing
        CloudConnection? connection = cloud ? await _connector.ConnectAsync(projectId, interactive, cancellationToken) : null;

        // The Products are chosen before anything is written, as the creator adds their extras
        IReadOnlyList<string> selected = noProducts ? []
            : settings.Add.Count > 0 ? settings.Add
            : interactive ? await _productPrompt.SelectAsync(catalog.GetAddable(cloud), cancellationToken)
            : [];

        if (cloud is false && string.IsNullOrWhiteSpace(_environment.GetVariable(CloudCredentialsResolver.ProjectIdVariable)) is false)
        {
            _reporter.Warning(
                $"{CloudCredentialsResolver.ProjectIdVariable} is set, but the new Umbraco project isn't for Umbraco Cloud, so it was ignored.",
                "Use --cloud to create an Umbraco Cloud project.");
        }

        PackagePlan plan = PackagePlan.Create(catalog, cloud, selected, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        // Before anything is written: a package without a compatible version would otherwise leave a project that blocks the next run
        IReadOnlyList<PackageOutcome> packageResults = await RetryOnNetworkFailureAsync(() => _packageInstaller.ResolveAsync(plan, cmsVersion, cancellationToken), interactive, cancellationToken);

        var filesWritten = new List<string>();
        Directory.CreateDirectory(repositoryRoot);
        string projectPath = await _creator.CreateAsync(name, repositoryRoot, cmsVersion, settings.DevelopmentMode ?? "ide", settings.ExcludeGitignore, plan.Products, settings.TemplateOptions, filesWritten, cancellationToken);
        if (cloud)
        {
            _readiness.AddScaffold(repositoryRoot, projectPath, cmsVersion.Major, settings.IsGitDeployment, catalog, filesWritten);
        }

        UmbracoMajor major = await RetryOnNetworkFailureAsync(() => _releases.GetMajorAsync(cmsVersion.Major, cancellationToken), interactive, cancellationToken);
        await _packageInstaller.InstallAsync(packageResults, projectPath, cancellationToken);
        // Before the build, which puts the UserSecretsId in the assembly the site reads it from
        // A key from UMBRACO_CLOUD_API_KEY isn't saved, so pull could fail without it: a failed pull is retried with connect, like the next step
        string pullRetryHint = $"Run 'umbraco cloud configuration connect --project \"{Path.GetRelativePath(currentDirectory, projectPath)}\"' to try again.";
        CloudSetUpOutcome? setUp = cloud ? await _readiness.SetUpUserSecretsAsync(projectPath, connection, pullRetryHint, cancellationToken) : null;
        bool built = await _packageInstaller.RestoreAndBuildAsync(projectPath, settings.NoBuild, cancellationToken);
        var result = NewResult.Create(created: true, cloud, settings.DeploymentType ?? "artifact", repositoryRoot, projectPath, cmsVersion, major, _timeProvider.GetUtcNow(), packageResults, setUp, built, filesWritten);

        foreach (string file in result.FilesWritten)
        {
            _reporter.Verbose($"Wrote {Path.GetRelativePath(currentDirectory, file)}");
        }

        _output.Write(result, CliJsonContext.Default.NewResult, _ => NewText.Format(result, plan.Products, currentDirectory, setUp?.PreviousUserSecretsId, startInRepositoryRoot: true));
        return ExitCodes.Success;
    }

    /// <summary>
    /// Gets whether an <c>--add</c> key is <c>none</c>, which chooses no Products (and skips the prompt).
    /// </summary>
    private static bool IsNoProducts(string key) => string.Equals(key, NoProductsKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves <c>--directory</c> from the current directory. The directory may not exist yet: it's created when the project is.
    /// </summary>
    private static string ResolveDirectory(string directory, string currentDirectory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new UsageException("--directory needs a path.", "Use --directory . for the current directory.");
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory, currentDirectory));
    }

    /// <summary>
    /// Refuses a directory that can't be created (it, or a parent, is a file), that already contains a project file, or that is inside a directory with a project file,
    /// from the current directory down. Any project file: new doesn't check whether it's an Umbraco project, which needs a restore.
    /// </summary>
    private static void EnsureCanCreateIn(string directory, string currentDirectory)
    {
        // Up to the first part that exists, which must be a directory
        for (string? path = directory; path is not null && Directory.Exists(path) is false; path = Path.GetDirectoryName(path))
        {
            if (File.Exists(path))
            {
                throw new UsageException($"'{path}' is a file, not a directory.", "Use --directory with a directory, or a path that doesn't exist yet.");
            }
        }

        string[] projectFiles = GetProjectFiles(directory);
        if (projectFiles.Length > 0)
        {
            throw new UsageException(
                $"'{directory}' already contains a project ({string.Join(", ", projectFiles)}).",
                "Run umbraco new in an empty directory.");
        }

        // A project above it compiles the new project's files too, through its default **/*.cs glob. Above the current directory isn't checked, as without --directory
        if (IsBelow(directory, currentDirectory) is false)
        {
            return;
        }

        for (string? parent = Path.GetDirectoryName(directory); parent is not null && (IsBelow(parent, currentDirectory) || IsSame(parent, currentDirectory)); parent = Path.GetDirectoryName(parent))
        {
            string[] parentProjectFiles = GetProjectFiles(parent);
            if (parentProjectFiles.Length > 0)
            {
                throw new UsageException(
                    $"'{parent}' contains a project ({string.Join(", ", parentProjectFiles)}), whose build would include the new project's files.",
                    "Use a --directory outside it.");
            }
        }
    }

    private static string[] GetProjectFiles(string directory)
        => Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.csproj").Select(Path.GetFileName).OfType<string>().Order(StringComparer.OrdinalIgnoreCase).ToArray()
            : [];

    private static bool IsSame(string path, string directory) => Path.GetRelativePath(directory, path) == ".";

    /// <summary>
    /// Gets whether <paramref name="path" /> is below <paramref name="directory" /> (not the same, not outside it, not on another drive).
    /// </summary>
    private static bool IsBelow(string path, string directory)
    {
        string relative = Path.GetRelativePath(directory, path);
        return relative != "." && relative != ".." && relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) is false && Path.IsPathRooted(relative) is false;
    }

    /// <summary>
    /// Asks whether to create the project in the current directory (the first choice, as without prompts) or in a new directory named after it.
    /// </summary>
    private async Task<string> AskDirectoryAsync(string name, string currentDirectory, CancellationToken cancellationToken)
    {
        string newDirectory = $"In a new directory named {name}";
        string selected = await _prompter.SelectAsync(DirectoryQuestion, [CurrentDirectoryChoice, newDirectory], cancellationToken);
        return selected == newDirectory ? Path.Combine(currentDirectory, name) : currentDirectory;
    }

    /// <summary>
    /// Runs a call to nuget.org; in an interactive run, a network failure asks whether to try again, so the answers already given aren't lost.
    /// </summary>
    private Task<T> RetryOnNetworkFailureAsync<T>(Func<Task<T>> call, bool interactive, CancellationToken cancellationToken)
        => NetworkRetry.RunAsync(call, interactive, _prompter, _reporter, cancellationToken);

    private async Task<NuGetVersion> ResolveNewVersionAsync(NewSettings settings, bool interactive, CancellationToken cancellationToken)
    {
        IReadOnlyList<NuGetVersion> versions = await RetryOnNetworkFailureAsync(() => _releases.GetTemplateVersionsAsync(cancellationToken), interactive, cancellationToken);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        NuGetVersion version;
        if (settings.Version is null && interactive)
        {
            var choices = new List<(string Label, NuGetVersion Version)>();
            foreach (IGrouping<int, NuGetVersion> group in versions.Where(candidate => candidate.IsPrerelease is false).GroupBy(candidate => candidate.Major).OrderByDescending(group => group.Key))
            {
                UmbracoMajor candidateMajor = await RetryOnNetworkFailureAsync(() => _releases.GetMajorAsync(group.Key, cancellationToken), interactive, cancellationToken);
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

        UmbracoMajor major = await RetryOnNetworkFailureAsync(() => _releases.GetMajorAsync(version.Major, cancellationToken), interactive, cancellationToken);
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
