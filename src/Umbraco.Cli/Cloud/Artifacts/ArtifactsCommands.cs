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
        Option<string> projectId = CloudCommands.CreateProjectIdOption();
        PagingOptions paging = new("artifacts");

        var command = new Command("list", "List the artifacts uploaded to the Umbraco Cloud project, for example to find the ID to deploy with --artifact-id.") { projectId };
        paging.AddTo(command);

        command.SetAction((parseResult, cancellationToken) => services()
            .GetRequiredService<ArtifactsListCommandHandler>()
            .HandleAsync(new ArtifactsListCommandSettings(parseResult.GetValue(projectId), paging.GetSettings(parseResult)), cancellationToken));

        return command;
    }

    private static Command CreateCreateCommand(Func<IServiceProvider> services)
    {
        Option<string> projectId = CloudCommands.CreateProjectIdOption();
        ArtifactOptions artifact = new();

        var command = new Command("create", "Upload a zip file, directory or published project as an artifact.") { projectId };
        artifact.AddTo(command);

        command.SetAction((parseResult, cancellationToken) => services()
            .GetRequiredService<ArtifactsCreateCommandHandler>()
            .HandleAsync(new ArtifactsCreateCommandSettings(parseResult.GetValue(projectId), artifact.GetSource(parseResult)), cancellationToken));

        return command;
    }
}
