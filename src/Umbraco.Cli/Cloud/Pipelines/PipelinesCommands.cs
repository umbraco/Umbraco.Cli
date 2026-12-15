using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;

namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// Defines <c>umbraco cloud pipelines</c> and its <c>create</c> command.
/// </summary>
internal static class PipelinesCommands
{
    public static Command Create(Func<IServiceProvider> services)
    {
        Option<string> projectId = CloudCommands.CreateProjectIdOption();
        Option<string> provider = new Option<string>("--provider")
        {
            Description = "The CI system: github (GitHub Actions) or azure-devops (Azure Pipelines). Asked for when it's left out.",
        }.AcceptOnlyFromAmong(PipelineProviders.GitHubValue, PipelineProviders.AzureDevOpsValue);
        var project = new Option<string>("--project")
        {
            Description = "The web project to publish: a project file, or a directory with one (default: the web project found from the current directory).",
        };
        var force = new Option<bool>("--force") { Description = "Overwrite the pipeline file when it exists." };
        var dryRun = new Option<bool>("--dry-run") { Description = "Write the pipeline to stdout instead of to its file." };
        var nonInteractive = new Option<bool>("--non-interactive") { Description = "Never prompt; fail when --provider is missing." };

        var create = new Command("create", "Write a starter pipeline that publishes the site and deploys it to each environment of its Umbraco Cloud project.")
        {
            provider,
            project,
            projectId,
            force,
            dryRun,
            nonInteractive,
        };
        create.SetAction((parseResult, cancellationToken) => services()
            .GetRequiredService<PipelinesCreateCommandHandler>()
            .HandleAsync(
                new PipelinesCreateCommandSettings(
                    parseResult.GetValue(projectId),
                    parseResult.GetValue(provider),
                    parseResult.GetValue(project),
                    parseResult.GetValue(force),
                    parseResult.GetValue(dryRun),
                    parseResult.GetValue(nonInteractive)),
                cancellationToken));

        return new Command("pipelines", "Write CI/CD pipelines that deploy to Umbraco Cloud.") { create };
    }
}
