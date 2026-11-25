using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;

namespace Umbraco.Cli.Cloud.Configuration;

/// <summary>
/// Defines <c>umbraco cloud configuration init</c> and <c>umbraco cloud configuration pull</c>.
/// </summary>
internal static class ConfigurationCommands
{
    public static Command Create(Func<IServiceProvider> services)
    {
        var initProjectId = new Option<string>("--project-id")
        {
            Description = $"The Umbraco Cloud project ID, from the Umbraco Cloud Portal (Configuration > CI/CD Flow) [env: {CloudCredentialsResolver.ProjectIdVariable}] (asked for when not given).",
        };
        var noPull = new Option<bool>("--no-pull") { Description = "Only save the project ID and CI/CD API key; don't pull the configuration." };
        var nonInteractive = new Option<bool>("--non-interactive") { Description = "Never prompt; fail when the project ID or CI/CD API key is missing." };

        var init = new Command(
            "init",
            $"Save the project ID and CI/CD API key of an Umbraco Cloud project in {Infrastructure.LocalEnvironmentFile.FileName} at the root of the repository (kept out of git), so the commands run in the repository use them, then pull the configuration. The CI/CD API key is read from the {CloudCredentialsResolver.ApiKeyVariable} environment variable, or asked for without echoing it.")
        {
            initProjectId,
            noPull,
            nonInteractive,
        };
        init.SetAction((parseResult, cancellationToken) => services().GetRequiredService<ConfigurationInitCommandHandler>().HandleAsync(
            parseResult.GetValue(initProjectId),
            parseResult.GetValue(noPull),
            parseResult.GetValue(nonInteractive),
            cancellationToken));

        var projectId = new Option<string>("--project-id")
        {
            Description = $"The Umbraco Cloud project ID [env: {CloudCredentialsResolver.ProjectIdVariable}] (default: the one saved by 'umbraco cloud configuration init', else Deploy:Project:Id in the umbraco-cloud.json of the Umbraco project in the repository).",
        };

        var environment = new Option<string>("--environment", "-e")
        {
            Description = "The alias of the environment to pull the configuration of (default: the leftmost mainline environment, usually Development).",
        };

        var pull = new Command(
            "pull",
            $"Pull the configuration values and secrets for local development from Umbraco Cloud into {Infrastructure.LocalEnvironmentFile.FileName} at the root of the repository (kept out of git), keeping the saved project ID and CI/CD API key. Needs the {CloudCredentialsResolver.ApiKeyVariable} environment variable, or 'umbraco cloud configuration init' first.")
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

        return new Command("configuration", "Work with the configuration of an Umbraco Cloud project for local development.") { init, pull };
    }
}
