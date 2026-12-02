using System.Globalization;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// <c>umbraco cloud deployments artifacts</c>: lists the Artifacts uploaded to a project.
/// </summary>
internal sealed class ArtifactsListCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly IOutput _output;

    public ArtifactsListCommandHandler(IEnvironment environment, ICloudApiClient cloudApiClient, IOutput output)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _output = output;
    }

    public async Task<int> HandleAsync(ArtifactsListCommandSettings settings, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, settings.Config);
        ArtifactPage page = await _cloudApiClient.ListArtifactsAsync(credentials, settings.Paging.Skip, settings.Paging.Take, cancellationToken);

        _output.Write(page, CliJsonContext.Default.ArtifactPage, result => FormatText(result, settings.Paging));
        return ExitCodes.Success;
    }

    private static string FormatText(ArtifactPage page, PagingSettings paging)
    {
        if (page.Artifacts.Count == 0)
        {
            return page.TotalItems == 0
                ? "No artifacts have been uploaded to this project."
                : string.Create(CultureInfo.InvariantCulture, $"No artifacts after skipping {paging.Skip} (the project has {page.TotalItems}).");
        }

        return TextTable.Format(
                ["ID", "Created (UTC)", "Size", "Type", "Version", "Description"],
                page.Artifacts.Select(artifact => new[]
                {
                    artifact.ArtifactId,
                    CloudText.FormatUtc(artifact.CreatedUtc),
                    ByteSize.Format(artifact.FileSize),
                    FormatType(artifact.DetectedDeploymentType),
                    TextTable.Cell(artifact.Version),
                    TextTable.Cell(artifact.Description),
                }))
            + Paging.Describe(paging, page.Artifacts.Count, page.TotalItems, "artifact", "artifacts");
    }

    /// <summary>
    /// Shows the detected deployment type with the values of <c>--type</c>.
    /// </summary>
    private static string FormatType(string? detectedDeploymentType) => detectedDeploymentType switch
    {
        DeploymentTypes.Artifact => "artifact",
        DeploymentTypes.Git => "git",
        _ => TextTable.Cell(detectedDeploymentType),
    };
}
