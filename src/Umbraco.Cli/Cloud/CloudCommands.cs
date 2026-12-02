using System.CommandLine;
using Umbraco.Cli.Cloud.Deployments;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Defines <c>umbraco cloud</c> with its <c>environments</c>, <c>deployments</c>, <c>artifacts</c> and <c>configuration</c> groups, and the options they share.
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
        };

    internal static Option<string> CreateProjectIdOption(bool fromPath) => new("--project-id")
    {
        Description = fromPath
            ? $"The Umbraco Cloud project ID [env: {CloudCredentialsResolver.ProjectIdVariable}] (default: Deploy:Project:Id in the umbraco-cloud.json of --config, --path or the Umbraco project in the repository)."
            : $"The Umbraco Cloud project ID [env: {CloudCredentialsResolver.ProjectIdVariable}] (default: Deploy:Project:Id in the umbraco-cloud.json of --config or the Umbraco project in the repository).",
    };

    internal static Option<string> CreateConfigOption(bool fromPath) => new("--config")
    {
        Description = fromPath
            ? "The umbraco-cloud.json to read the project ID from, or a folder containing it (default: the one in --path, else the one of the Umbraco project in the repository)."
            : "The umbraco-cloud.json to read the project ID from, or a folder containing it (default: the one of the Umbraco project in the repository).",
    };
}
