using Microsoft.Extensions.DependencyInjection;
using Spectre.Console;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Artifacts;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Cloud.Deployments;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Cloud.Pipelines;
using Umbraco.Cli.Cloud.Prepare;
using Umbraco.Cli.Cloud.Readiness;
using Umbraco.Cli.Deploy;
using Umbraco.Cli.Deploy.Configuration;
using Umbraco.Cli.Deploy.ProjectDetection;
using Umbraco.Cli.Deploy.Schema;
using Umbraco.Cli.Deploy.Schema.Api;
using Umbraco.Cli.Infrastructure.NuGet;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.New;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.Infrastructure;

/// <summary>
/// Registers the services of all commands.
/// </summary>
internal static class ServiceRegistration
{
    public const string ApiUrlVariable = "UMBRACO_CLOUD_API_URL";

    public static void AddCliServices(IServiceCollection services, GlobalSettings settings, IEnvironment environment, TextWriter stdout, TextWriter stderr)
    {
        // The API URL decides where the CI/CD API key is sent, so it's only read from the process environment: a file committed to a cloned
        // repository can't send the key elsewhere
        string? apiUrl = environment.GetVariable(ApiUrlVariable);

        services.AddSingleton(settings);
        services.AddSingleton(environment);
        services.AddSingleton(TimeProvider.System);

        // Output and progress
        services.AddSingleton<IOutput>(provider => new ConsoleOutput(settings, stdout, provider.GetRequiredService<IReporter>()));
        services.AddSingleton(_ => AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(stderr) }));
        services.AddSingleton<IReporter>(provider => TerminalDetection.UseLiveProgress(settings, environment)
            ? new LiveReporter(
                provider.GetRequiredService<IAnsiConsole>(),
                new TaskbarProgress(stderr, TerminalDetection.SupportsTaskbarProgress(environment)),
                provider.GetRequiredService<TimeProvider>(),
                settings.Verbose)
            : new PlainReporter(stderr, provider.GetRequiredService<TimeProvider>(), settings.Verbose));
        services.AddSingleton<IPrompter, SpectrePrompter>();

        // External tools
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IGit, Git>();
        services.AddSingleton<IDotnetCli, DotnetCli>();

        // Umbraco Cloud
        services.AddHttpClient<ICloudApiClient, CloudApiClient>(client =>
        {
            client.BaseAddress = CloudApiClient.GetBaseAddress(apiUrl, ApiUrlVariable);
            client.Timeout = Timeout.InfiniteTimeSpan;
        });

        // Artifacts are uploaded straight to storage, to the URL the API gives (the Azure Storage SDK times out and retries each request itself)
        services.AddHttpClient<IArtifactStorageClient, ArtifactStorageClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddSingleton<ArtifactZipBuilder>();
        services.AddSingleton<ArtifactPublisher>();
        services.AddTransient<ArtifactUploader>();
        services.AddTransient<DeploymentWaiter>();
        services.AddTransient<ArtifactsCreateCommandHandler>();
        services.AddTransient<DeploymentsCreateCommandHandler>();
        services.AddTransient<DeploymentsStatusCommandHandler>();
        services.AddTransient<SlotDecisionCommandHandler>();
        services.AddTransient<DeploymentsListCommandHandler>();
        services.AddTransient<ArtifactsListCommandHandler>();
        services.AddTransient<ArtifactsShowCommandHandler>();
        services.AddTransient<EnvironmentsListCommandHandler>();
        services.AddTransient<EnvironmentAliasExplainer>();
        services.AddSingleton(CliVersion.Current);
        services.AddTransient<PipelinesCreateCommandHandler>();

        // NuGet and Umbraco releases (the registration API is served gzip-compressed)
        services.AddHttpClient<INuGetClient, NuGetClient>()
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
        services.AddSingleton<UmbracoReleases>();
        services.AddSingleton<PackageVersionResolver>();

        // umbraco new and umbraco cloud prepare
        services.AddTransient<UmbracoProjectCreator>();
        services.AddTransient<PackageInstaller>();
        services.AddTransient<ProductPrompt>();
        services.AddTransient<CloudReadiness>();
        services.AddTransient<NewCommandHandler>();
        // Not reachable from the command tree since #74432, but kept so the tests can add umbraco cloud prepare back (see CliApplication)
        services.AddTransient<CloudPrepareCommandHandler>();

        // umbraco cloud configuration
        services.AddTransient<LocalConfigurationPuller>();
        services.AddTransient<CloudConnector>();
        services.AddTransient<ConfigurationConnectCommandHandler>();
        services.AddTransient<ConfigurationPullCommandHandler>();

        // Umbraco Deploy (secrets are only generated for Umbraco Deploy On-Premises; Umbraco Cloud provisions its own)
        services.AddSingleton<Func<string>>(ApiSecret.Generate);
        services.AddSingleton<Func<Guid>>(Guid.NewGuid);
        services.AddSingleton<IDeployConfigurationWriter, OnPremisesConfigurationWriter>();
        services.AddSingleton<IDeployConfigurationWriter, CloudConfigurationWriter>();
        services.AddSingleton<DeployPackageDetector>();
        services.AddTransient<InitCommandHandler>();

        // Umbraco Deploy schema deployments (the base URL differs per Environment, so requests use absolute URIs)
        services.AddHttpClient<IDeployApiClient, DeployApiClient>(client => client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddTransient<SchemaDeploymentWaiter>();
        services.AddTransient<SchemaDeployCommandHandler>();
        services.AddTransient<SchemaShowCommandHandler>();
    }
}
