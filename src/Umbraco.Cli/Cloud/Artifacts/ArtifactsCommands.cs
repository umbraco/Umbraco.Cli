using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// Defines <c>umbraco cloud artifacts list|create</c>.
/// </summary>
internal static class ArtifactsCommands
{
    public static Command Create(Func<IServiceProvider> services)
        => new("artifacts", "Upload artifacts to Umbraco Cloud and list them.")
        {
            CreateListCommand(services),
            CreateCreateCommand(services),
        };

    private static Command CreateListCommand(Func<IServiceProvider> services)
    {
        Option<string> projectId = CloudCommands.CreateProjectIdOption(fromPath: false);
        Option<string> config = CloudCommands.CreateConfigOption(fromPath: false);
        PagingOptions paging = new("artifacts");

        var command = new Command("list", "List the artifacts uploaded to the Umbraco Cloud project, for example to find the ID to deploy with --artifact-id.") { projectId, config };
        paging.AddTo(command);

        command.SetAction((parseResult, cancellationToken) => services()
            .GetRequiredService<ArtifactsListCommandHandler>()
            .HandleAsync(new ArtifactsListCommandSettings(parseResult.GetValue(projectId), parseResult.GetValue(config), paging.GetSettings(parseResult)), cancellationToken));

        return command;
    }

    private static Command CreateCreateCommand(Func<IServiceProvider> services)
    {
        Option<string> projectId = CloudCommands.CreateProjectIdOption(fromPath: true);
        Option<string> config = CloudCommands.CreateConfigOption(fromPath: true);
        ArtifactOptions artifact = new();

        var command = new Command("create", "Upload a zip file or directory as an artifact.") { projectId, config };
        artifact.AddTo(command);
        command.Validators.Add(result =>
        {
            if (result.GetValue(artifact.File) is not null && result.GetValue(artifact.Path) is not null)
            {
                result.AddError("Specify only one of --file or --path.");
            }
        });

        command.SetAction((parseResult, cancellationToken) => services()
            .GetRequiredService<ArtifactsCreateCommandHandler>()
            .HandleAsync(new ArtifactsCreateCommandSettings(parseResult.GetValue(projectId), artifact.GetSource(parseResult), parseResult.GetValue(config)), cancellationToken));

        return command;
    }
}
