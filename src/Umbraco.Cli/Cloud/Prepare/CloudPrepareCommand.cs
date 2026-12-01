using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;

namespace Umbraco.Cli.Cloud.Prepare;

/// <summary>
/// Defines <c>umbraco cloud prepare</c>.
/// </summary>
/// <remarks>
/// Not registered since #74432: <c>umbraco new</c> makes a project ready for Umbraco Cloud, and <c>umbraco cloud prepare</c> is kept only to be brought back.
/// It is tested through the extension point of <see cref="Infrastructure.CliApplication" />, which adds it to the command tree in the tests.
/// </remarks>
internal static class CloudPrepareCommand
{
    public static Command Create(Func<IServiceProvider> services)
    {
        var project = new Option<string>("--project") { Description = "The Umbraco project to prepare: its project file, or a directory containing it (default: the current directory)." };
        var deploymentType = new Option<string>("--deployment-type")
        {
            Description = "How the project is deployed to Umbraco Cloud: artifact (published output, the default) or git (source code, with the .umbraco file).",
            DefaultValueFactory = _ => "artifact",
            HelpName = "artifact|git",
        }.AcceptOnlyFromAmong("artifact", "git");
        var add = new Option<string[]>("--add") { Description = "A Product to add, such as forms (repeatable).", AllowMultipleArgumentsPerToken = false, HelpName = "product" };
        var noBuild = new Option<bool>("--no-build") { Description = "Restore the project, but don't build it." };
        var nonInteractive = new Option<bool>("--non-interactive") { Description = "Never prompt; use defaults or fail when a required value is missing." };

        var command = new Command("prepare", "Prepare an existing Umbraco project for Umbraco Cloud.")
        {
            project,
            deploymentType,
            add,
            noBuild,
            nonInteractive,
        };

        command.SetAction((parseResult, cancellationToken) =>
        {
            var settings = new CloudPrepareSettings
            {
                Project = parseResult.GetValue(project),
                DeploymentType = parseResult.GetValue(deploymentType) ?? "artifact",
                Add = parseResult.GetValue(add) ?? [],
                NoBuild = parseResult.GetValue(noBuild),
                NonInteractive = parseResult.GetValue(nonInteractive),
            };

            return services().GetRequiredService<CloudPrepareCommandHandler>().HandleAsync(settings, cancellationToken);
        });

        return command;
    }
}
