using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;

namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// Defines <c>umbraco cloud configuration connect</c> and <c>umbraco cloud configuration pull</c>.
/// </summary>
internal static class ConfigurationCommands
{
    public static Command Create(Func<IServiceProvider> services)
    {
        var connectProjectId = new Option<string>("--project-id")
        {
            Description = $"The Umbraco Cloud project ID, from the Umbraco Cloud Portal (Configuration > CI/CD Flow) [env: {CloudCredentialsResolver.ProjectIdVariable}] (asked for when not given).",
        };
        var project = new Option<string>("--project")
        {
            Description = "The Umbraco project to set up: its project file, or a directory containing it (default: the one found from the current directory, which you're asked to confirm when it's in another directory).",
        };
        var noPull = new Option<bool>("--no-pull") { Description = "Only set the UserSecretsId and save the CI/CD API key; don't pull the configuration." };
        var nonInteractive = new Option<bool>("--non-interactive") { Description = "Never prompt; fail when the project ID or CI/CD API key is missing, and take the project found without asking." };

        var connect = new Command(
            "connect",
            $"Set up the Umbraco project for local development with an Umbraco Cloud project: set its UserSecretsId to umbraco-cloud-{{project ID}} (commit that), save the CI/CD API key in the CLI's credentials file in your user profile, so the commands run in the repository use them, then pull the configuration into the project's .NET user secrets. The CI/CD API key is read from the {CloudCredentialsResolver.ApiKeyVariable} environment variable, or asked for without echoing it.")
        {
            connectProjectId,
            project,
            noPull,
            nonInteractive,
        };
        connect.SetAction((parseResult, cancellationToken) => services().GetRequiredService<ConfigurationConnectCommandHandler>().HandleAsync(
            parseResult.GetValue(connectProjectId),
            parseResult.GetValue(project),
            parseResult.GetValue(noPull),
            parseResult.GetValue(nonInteractive),
            cancellationToken));

        var projectId = new Option<string>("--project-id")
        {
            Description = $"The Umbraco Cloud project ID [env: {CloudCredentialsResolver.ProjectIdVariable}] (default: the one in the UserSecretsId set by 'umbraco cloud configuration connect', else Deploy:Project:Id in the umbraco-cloud.json of the Umbraco project in the repository).",
        };

        var environment = new Option<string>("--environment", "-e")
        {
            Description = "The alias of the environment to pull the configuration of (default: the leftmost mainline environment, usually Development).",
        };

        var pull = new Command(
            "pull",
            $"Pull the configuration values and secrets for local development from Umbraco Cloud into the .NET user secrets of the Umbraco project, which the site reads when it runs in Development. The values of the previous pull are replaced; your own user secrets are kept. Needs 'umbraco cloud configuration connect' first (the {CloudCredentialsResolver.ApiKeyVariable} environment variable takes precedence over the saved CI/CD API key).")
        {
            projectId,
            environment,
        };
        pull.Validators.Add(result =>
        {
            // A script passing an unset variable would otherwise pull the default environment, not the one it meant
            if (result.GetValue(environment) is string alias && string.IsNullOrWhiteSpace(alias))
            {
                result.AddError("--environment needs the alias of an environment.");
            }
        });
        pull.SetAction((parseResult, cancellationToken) => services().GetRequiredService<ConfigurationPullCommandHandler>().HandleAsync(
            parseResult.GetValue(projectId),
            parseResult.GetValue(environment),
            cancellationToken));

        return new Command("configuration", "Work with the configuration of an Umbraco Cloud project for local development.") { connect, pull };
    }
}
