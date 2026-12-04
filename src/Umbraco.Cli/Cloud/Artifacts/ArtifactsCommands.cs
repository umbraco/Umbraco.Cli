using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// Defines <c>umbraco cloud artifacts list|show|create</c>.
/// </summary>
internal static class ArtifactsCommands
{
    public static Command Create(Func<IServiceProvider> services)
        => new("artifacts", "Upload artifacts to Umbraco Cloud, list them and show their details.")
        {
            CreateListCommand(services),
            CreateShowCommand(services),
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

    private static Command CreateShowCommand(Func<IServiceProvider> services)
    {
        Option<string> projectId = CloudCommands.CreateProjectIdOption(fromPath: false);
        Option<string> config = CloudCommands.CreateConfigOption(fromPath: false);
        var artifactId = new Option<string>("--artifact-id")
        {
            Description = "The ID of the artifact, as shown by artifacts list or when it was uploaded.",
            Required = true,
        };

        var command = new Command("show", "Show the details of an artifact uploaded to the Umbraco Cloud project.") { artifactId, projectId, config };

        // An empty value (such as an unset variable in a pipeline) would otherwise request the list of artifacts, and '.' or '..' are dropped
        // from the URL as dot segments, which reaches the list of artifacts or deployments: both would be shown as an empty artifact
        command.Validators.Add(result =>
        {
            string? value = result.GetValue(artifactId);
            if (value is not null && string.IsNullOrWhiteSpace(value))
            {
                result.AddError($"{artifactId.Name} can't be empty.");
            }
            else if (value is "." or "..")
            {
                result.AddError($"{artifactId.Name} can't be '.' or '..'.");
            }
        });

        command.SetAction((parseResult, cancellationToken) => services()
            .GetRequiredService<ArtifactsShowCommandHandler>()
            .HandleAsync(new ArtifactsShowCommandSettings(parseResult.GetValue(projectId), parseResult.GetValue(config), parseResult.GetRequiredValue(artifactId)), cancellationToken));

        return command;
    }

    private static Command CreateCreateCommand(Func<IServiceProvider> services)
    {
        Option<string> projectId = CloudCommands.CreateProjectIdOption(fromPath: true);
        Option<string> config = CloudCommands.CreateConfigOption(fromPath: true);
        ArtifactOptions artifact = new();

        var command = new Command("create", "Upload a zip file or directory as an artifact.") { projectId, config };
        artifact.AddTo(command);

        command.SetAction((parseResult, cancellationToken) => services()
            .GetRequiredService<ArtifactsCreateCommandHandler>()
            .HandleAsync(new ArtifactsCreateCommandSettings(parseResult.GetValue(projectId), artifact.GetSource(parseResult), parseResult.GetValue(config)), cancellationToken));

        return command;
    }
}
