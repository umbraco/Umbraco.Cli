using System.CommandLine;
using System.CommandLine.Parsing;
using Microsoft.Extensions.DependencyInjection;

namespace Umbraco.Cli.New;

/// <summary>
/// Defines <c>umbraco new</c>.
/// </summary>
internal static class NewCommand
{
    public static Command Create(Func<IServiceProvider> services)
    {
        var cloud = new Option<bool?>("--cloud")
        {
            Description = "Whether the new Umbraco project is hosted on Umbraco Cloud: --cloud (or --cloud true) adds what Umbraco Cloud needs, including Umbraco Deploy; --cloud false doesn't (the default without prompts).",
            HelpName = "true|false",
            Arity = ArgumentArity.ZeroOrOne,
            CustomParser = ParseCloud,
        };
        var deploymentType = new Option<string>("--deployment-type")
        {
            Description = "How the project is deployed to Umbraco Cloud (implies --cloud): artifact (published output, the default) or git (source code, with the .umbraco file and README.md of a Cloud repository).",
            HelpName = "artifact|git",
        }.AcceptOnlyFromAmong("artifact", "git");
        var projectId = new Option<string>("--project-id")
        {
            Description = "The Umbraco Cloud project ID, from the Umbraco Cloud Portal (Configuration > CI/CD Flow). Implies --cloud.",
            HelpName = "project-id",
        };
        var name = new Option<string>("--name", "-n") { Description = "The name of the new Umbraco project." };
        var directory = new Option<string>("--directory")
        {
            Description = "The directory to create the new Umbraco project in, created when it doesn't exist. Without it, an interactive terminal asks whether to use the current directory or a new one named after the project; without prompts, it's the current directory.",
            HelpName = "path",
        };
        var version = new Option<string>("--version") { Description = "The Umbraco version of the new project: latest (default), lts, rc, beta, next, a major (17), a major.minor (17.2) or an exact version.", HelpName = "version" };
        var developmentMode = new Option<string>("--development-mode")
        {
            Description = "How the new project is developed: ide (default: Production runtime mode, models as source code) or backoffice (as in the Cloud scaffold).",
            HelpName = "ide|backoffice",
        }.AcceptOnlyFromAmong("ide", "backoffice");
        var excludeGitignore = new Option<bool>("--exclude-gitignore") { Description = "Don't create .gitignore files (the .NET one at the repository root and the template's Umbraco-specific one in the project)." };
        var add = new Option<string[]>("--add") { Description = "A Product to add, such as deploy or forms (repeatable; Umbraco Cloud includes both), or none for no Products.", AllowMultipleArgumentsPerToken = false, HelpName = "product" };
        var allowEndOfLife = new Option<bool>("--allow-end-of-life") { Description = "Allow creating a project on an end-of-life Umbraco version." };
        var noBuild = new Option<bool>("--no-build") { Description = "Restore the project, but don't build it." };
        var nonInteractive = new Option<bool>("--non-interactive") { Description = "Never prompt; use defaults or fail when a required value is missing." };
        var templateOptions = new Argument<string[]>("template-options")
        {
            Description = "Options passed to 'dotnet new umbraco' after --, e.g. -- --development-database-type SQLite.",
            Arity = ArgumentArity.ZeroOrMore,
        };

        var command = new Command("new", "Create a new Umbraco project, in the current directory or a new one, optionally for Umbraco Cloud.")
        {
            cloud,
            deploymentType,
            projectId,
            name,
            directory,
            version,
            developmentMode,
            excludeGitignore,
            add,
            allowEndOfLife,
            noBuild,
            nonInteractive,
            templateOptions,
        };

        command.Validators.Add(result =>
        {
            if (result.GetValue(cloud) is false && result.GetResult(deploymentType) is not null)
            {
                result.AddError("--deployment-type can only be used for an Umbraco Cloud project.");
            }

            if (result.GetValue(cloud) is false && result.GetResult(projectId) is not null)
            {
                result.AddError("--project-id can only be used for an Umbraco Cloud project.");
            }
        });

        command.SetAction((parseResult, cancellationToken) =>
        {
            IReadOnlyList<string> forwardedTemplateOptions = ForwardedTemplateOptions.Get(parseResult, templateOptions);
            var settings = new NewSettings
            {
                Cloud = parseResult.GetValue(cloud),
                DeploymentType = parseResult.GetValue(deploymentType),
                ProjectId = parseResult.GetValue(projectId),
                Name = parseResult.GetValue(name),
                Directory = parseResult.GetValue(directory),
                Version = parseResult.GetValue(version),
                DevelopmentMode = parseResult.GetValue(developmentMode),
                ExcludeGitignore = parseResult.GetValue(excludeGitignore),
                Add = parseResult.GetValue(add) ?? [],
                AllowEndOfLife = parseResult.GetValue(allowEndOfLife),
                NoBuild = parseResult.GetValue(noBuild),
                NonInteractive = parseResult.GetValue(nonInteractive),
                TemplateOptions = forwardedTemplateOptions,
            };

            return services().GetRequiredService<NewCommandHandler>().HandleAsync(settings, cancellationToken);
        });

        return command;
    }

    /// <summary>
    /// Parses <c>--cloud</c> like a flag: bare it means <c>true</c>, and it only takes a following <c>true</c> or <c>false</c>. Any other token is left for the
    /// parser, so a value typed after it is refused as a token before <c>--</c> without being repeated (see ADR 0012), as after any other flag.
    /// </summary>
    private static bool? ParseCloud(ArgumentResult result)
    {
        if (result.Tokens.Count == 0)
        {
            return true;
        }

        if (bool.TryParse(result.Tokens[0].Value, out bool value))
        {
            return value;
        }

        result.OnlyTake(0);
        return true;
    }
}
