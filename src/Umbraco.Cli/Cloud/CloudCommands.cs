using System.CommandLine;
using Umbraco.Cli.Cloud.Deployments;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Defines <c>umbraco cloud</c> with its <c>environments</c>, <c>deployments</c>, <c>artifacts</c>, <c>configuration</c> and <c>pipelines</c> groups, and the options they share.
/// </summary>
internal static class CloudCommands
{
    public static Command Create(Func<IServiceProvider> services)
        => new("cloud", "Work with Umbraco Cloud projects.")
        {
            Environments.EnvironmentsCommands.Create(services),
            DeploymentsCommands.Create(services),
            Artifacts.ArtifactsCommands.Create(services),
            Configuration.ConfigurationCommands.Create(services),
            Pipelines.PipelinesCommands.Create(services),
        };

    internal static Option<string> CreateProjectIdOption() => new("--project-id")
    {
        Description = $"The Umbraco Cloud project ID [env: {CloudCredentialsResolver.ProjectIdVariable}] (default: the connected project, set up with umbraco cloud configuration connect).",
    };
}
