using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;

namespace Umbraco.Cli.Cloud.Environments;

/// <summary>
/// Defines <c>umbraco cloud environments list</c>.
/// </summary>
internal static class EnvironmentsCommands
{
    public static Command Create(Func<IServiceProvider> services)
    {
        Option<string> projectId = CloudCommands.CreateProjectIdOption(fromPath: false);
        Option<string> config = CloudCommands.CreateConfigOption(fromPath: false);

        var list = new Command("list", "List the environments of the Umbraco Cloud project, in promotion order, with whether a deployment can target them.") { projectId, config };
        list.SetAction((parseResult, cancellationToken) => services()
            .GetRequiredService<EnvironmentsListCommandHandler>()
            .HandleAsync(parseResult.GetValue(projectId), parseResult.GetValue(config), cancellationToken));

        return new Command("environments", "Work with the environments of an Umbraco Cloud project.") { list };
    }
}
