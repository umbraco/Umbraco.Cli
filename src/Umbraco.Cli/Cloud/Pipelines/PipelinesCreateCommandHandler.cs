using System.Globalization;
using System.Text;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Deploy.ProjectDetection;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// <c>umbraco cloud pipelines create</c>: writes a starter pipeline that publishes the site and uploads it once, then deploys the same artifact to each mainline Environment
/// of its Umbraco Cloud project in turn.
/// </summary>
internal sealed class PipelinesCreateCommandHandler
{
    private const string GitDeploymentExample = "https://github.com/umbraco/Umbraco.Cli/blob/develop/docs/examples/github-actions/git-deployment.yml";

    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly IPrompter _prompter;
    private readonly IOutput _output;
    private readonly IReporter _reporter;
    private readonly TimeProvider _timeProvider;
    private readonly CliVersion _cliVersion;
    private readonly IGit _git;

    public PipelinesCreateCommandHandler(
        IEnvironment environment,
        ICloudApiClient cloudApiClient,
        IPrompter prompter,
        IOutput output,
        IReporter reporter,
        TimeProvider timeProvider,
        CliVersion cliVersion,
        IGit git)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _prompter = prompter;
        _output = output;
        _reporter = reporter;
        _timeProvider = timeProvider;
        _cliVersion = cliVersion;
        _git = git;
    }

    public async Task<int> HandleAsync(PipelinesCreateCommandSettings settings, CancellationToken cancellationToken)
    {
        string currentDirectory = _environment.CurrentDirectory;
        string root = RepositoryRoot.Find(currentDirectory)
            ?? throw new UsageException($"{currentDirectory} isn't in a git repository.", "Run umbraco cloud pipelines create in the git repository of the site.");

        PipelineProvider provider = await ResolveProviderAsync(settings, cancellationToken);
        IPipelineFile file = PipelineFiles.For(provider);
        string path = Path.Combine(root, file.RelativePath);
        if (File.Exists(path) && settings.Force is false && settings.DryRun is false)
        {
            throw new UsageException($"{file.RelativePath} already exists.", "Use --force to overwrite it.");
        }

        // Found before the credentials, so a published project's own connection is used, as for artifacts create --project (ADR 0019). Without --project it's the
        // connected project the other Cloud commands find (by its fixed UserSecretsId, also below the repository root, as an Artifact project has no .umbraco file),
        // else the project in the current directory
        string? projectFile = settings.Project is { } project
            ? ProjectLocator.Locate(project, currentDirectory)
            : WebProjectLocator.FindCloudProject(currentDirectory)?.CsprojPath ?? WebProjectLocator.FindProject(currentDirectory);
        if (projectFile is not null && WebProjectLocator.IsInside(projectFile, root) is false)
        {
            throw new UsageException($"{projectFile} is outside the git repository {root}.", "Use a project inside the repository.");
        }

        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, projectFile: projectFile);
        ProjectEnvironmentList environments = await _cloudApiClient.ListEnvironmentsAsync(credentials, cancellationToken);
        if (environments.DeploymentType is null)
        {
            throw new CliException($"Umbraco Cloud didn't say which deployment type project {credentials.ProjectId} uses.");
        }

        if (DeploymentTypes.IsGit(environments.DeploymentType))
        {
            throw new CliException(
                $"Umbraco Cloud project {credentials.ProjectId} uses Git deployments, and pipelines create only writes pipelines for Artifact deployments.",
                hint: $"See the Git deployment example: {GitDeploymentExample}");
        }

        if (projectFile is null)
        {
            throw new UsageException($"No web project was found in {currentDirectory}.", "Use --project to choose the project to publish.");
        }

        PipelinePlan plan = PipelinePlanner.Plan(environments, credentials.ProjectId, provider);
        var sdk = new DotnetSdk(
            File.Exists(Path.Combine(root, "global.json")),
            $"{Math.Max(10, CsprojTargetFramework.ReadMajor(projectFile) ?? 10)}.0.x");
        string projectPath = Path.GetRelativePath(root, projectFile).Replace('\\', '/');

        // The repository's default branch, so a repository on master gets a pipeline that runs; main (GitHub's and Azure DevOps' default) when git can't say
        string branch = await _git.GetDefaultBranchAsync(root, cancellationToken) ?? "main";
        string content = file.Write(new PipelineFileInput(plan, projectPath, branch, sdk, _cliVersion.PackageVersion, DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime)));

        if (_cliVersion.IsPublicRelease is false)
        {
            _reporter.Warning(
                $"The pipeline installs Umbraco CLI {_cliVersion.PackageVersion}, which isn't published on nuget.org.",
                $"Change UMBRACO_CLI_VERSION in {file.RelativePath} to a released version before the first run.");
        }

        var result = new PipelinesCreateResult(
            file.RelativePath,
            PipelineProviders.ToOptionValue(provider),
            credentials.ProjectId,
            projectPath,
            branch,
            [.. plan.Targets.Select(target => new PipelineEnvironmentResult(target.Alias, target.RollingUpdate))],
            plan.FlexibleAliases,
            plan.SkippedAliases,
            file.SetupSteps(plan),
            Content: null);

        if (settings.DryRun)
        {
            _output.Write(result with { Content = content }, CliJsonContext.Default.PipelinesCreateResult, dryRun => dryRun.Content!.TrimEnd('\n'));
            _reporter.Info(FormatSetup(result));
            return ExitCodes.Success;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        AtomicFile.WriteAllBytes(path, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content));
        _output.Write(result, CliJsonContext.Default.PipelinesCreateResult, FormatText);
        return ExitCodes.Success;
    }

    private async Task<PipelineProvider> ResolveProviderAsync(PipelinesCreateCommandSettings settings, CancellationToken cancellationToken)
    {
        if (settings.Provider is { } value)
        {
            return PipelineProviders.Parse(value);
        }

        bool interactive = settings.NonInteractive is false && _environment.IsInputRedirected is false && _environment.IsErrorRedirected is false;
        if (interactive is false)
        {
            throw new UsageException("--provider is required when the command can't prompt.", "Add --provider github or --provider azure-devops.");
        }

        PipelineProvider[] providers = [PipelineProvider.GitHub, PipelineProvider.AzureDevOps];
        string selected = await _prompter.SelectAsync("Which CI system runs the pipeline?", [.. providers.Select(PipelineProviders.Label)], cancellationToken);
        return providers.First(candidate => PipelineProviders.Label(candidate) == selected);
    }

    private static string FormatText(PipelinesCreateResult result)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"Wrote {result.Path}: deploys to {string.Join(" → ", result.Environments.Select(environment => environment.Alias))}");
        string[] rolling = [.. result.Environments.Where(environment => environment.RollingUpdate).Select(environment => environment.Alias)];
        if (rolling.Length > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $" (rolling update on {string.Join(", ", rolling)})");
        }

        text.Append(CultureInfo.InvariantCulture, $". Runs on pushes to {result.Branch}");

        text.AppendLine(".");
        text.Append(FormatSetup(result));
        return text.ToString();
    }

    private static string FormatSetup(PipelinesCreateResult result)
    {
        var text = new StringBuilder();
        text.AppendLine("Before the first run:");
        foreach (string step in result.SetupSteps)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  - {step}");
        }

        string[] notDeployed = [.. result.FlexibleEnvironments, .. result.SkippedEnvironments];
        if (notDeployed.Length > 0)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"Not deployed: {string.Join(", ", notDeployed)}.");
        }

        return text.ToString().TrimEnd();
    }
}
