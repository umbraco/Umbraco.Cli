using Umbraco.Cli.New;
using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;

namespace Umbraco.Cli.Cloud.Init;

/// <summary>
/// Defines <c>umbraco cloud init</c>.
/// </summary>
internal static class CloudInitCommand
{
    public static Command Create(Func<IServiceProvider> services)
    {
        var deploymentType = new Option<string>("--deployment-type")
        {
            Description = "How the project is deployed to Umbraco Cloud: artifact (published output, the default) or git (source code, with the .umbraco file and README.md of a Cloud repository).",
            DefaultValueFactory = _ => "artifact",
            HelpName = "artifact|git",
        }.AcceptOnlyFromAmong("artifact", "git");
        var name = new Option<string>("--name", "-n") { Description = "The name of the new Umbraco project." };
        var version = new Option<string>("--version") { Description = "The Umbraco version of the new project: latest (default), lts, rc, beta, next, a major (17), a major.minor (17.2) or an exact version.", HelpName = "version" };
        var developmentMode = new Option<string>("--development-mode")
        {
            Description = "How the new project is developed: ide (default: Production runtime mode, models as source code) or backoffice (as in the Cloud scaffold).",
            HelpName = "ide|backoffice",
        }.AcceptOnlyFromAmong("ide", "backoffice");
        var excludeGitignore = new Option<bool>("--exclude-gitignore") { Description = "Don't create .gitignore files (the .NET one at the repository root and the template's Umbraco-specific one in the project)." };
        var add = new Option<string[]>("--add") { Description = "A Product to add, such as forms (repeatable).", AllowMultipleArgumentsPerToken = false, HelpName = "product" };
        var allowEndOfLife = new Option<bool>("--allow-end-of-life") { Description = "Allow creating a project on an end-of-life Umbraco version." };
        var noBuild = new Option<bool>("--no-build") { Description = "Restore the project, but don't build it." };
        var nonInteractive = new Option<bool>("--non-interactive") { Description = "Never prompt; use defaults or fail when a required value is missing." };
        var templateOptions = new Argument<string[]>("template-options")
        {
            Description = "Options passed to 'dotnet new umbraco' after --, e.g. -- --development-database-type SQLite.",
            Arity = ArgumentArity.ZeroOrMore,
        };

        var command = new Command("init", "Create a new Umbraco project for Umbraco Cloud, laid out like the Cloud scaffold.")
        {
            deploymentType,
            name,
            version,
            developmentMode,
            excludeGitignore,
            add,
            allowEndOfLife,
            noBuild,
            nonInteractive,
            templateOptions,
        };

        command.SetAction((parseResult, cancellationToken) =>
        {
            IReadOnlyList<string> forwardedTemplateOptions = ForwardedTemplateOptions.Get(parseResult, templateOptions);
            var settings = new CloudInitSettings
            {
                DeploymentType = parseResult.GetValue(deploymentType) ?? "artifact",
                Name = parseResult.GetValue(name),
                Version = parseResult.GetValue(version),
                DevelopmentMode = parseResult.GetValue(developmentMode),
                ExcludeGitignore = parseResult.GetValue(excludeGitignore),
                Add = parseResult.GetValue(add) ?? [],
                AllowEndOfLife = parseResult.GetValue(allowEndOfLife),
                NoBuild = parseResult.GetValue(noBuild),
                NonInteractive = parseResult.GetValue(nonInteractive),
                TemplateOptions = forwardedTemplateOptions,
            };

            return services().GetRequiredService<CloudInitCommandHandler>().HandleAsync(settings, cancellationToken);
        });

        return command;
    }
}
