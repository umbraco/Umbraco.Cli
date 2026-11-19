using System.Globalization;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// <c>umbraco cloud deployments artifacts</c>: lists the Artifacts uploaded to a project.
/// </summary>
internal sealed class ArtifactsCommandHandler
{
    private readonly IEnvironment _environment;
    private readonly ICloudApiClient _cloudApiClient;
    private readonly IOutput _output;

    public ArtifactsCommandHandler(IEnvironment environment, ICloudApiClient cloudApiClient, IOutput output)
    {
        _environment = environment;
        _cloudApiClient = cloudApiClient;
        _output = output;
    }

    public async Task<int> HandleAsync(ArtifactsCommandSettings settings, CancellationToken cancellationToken)
    {
        CloudCredentials credentials = CloudCredentialsResolver.Resolve(settings.ProjectId, _environment, settings.Config);
        ArtifactPage page = await Paging.GetAsync<ArtifactPage, ArtifactResponse>(
            settings.Paging,
            (skip, take) => _cloudApiClient.ListArtifactsAsync(credentials, skip, take, cancellationToken),
            page => page.Artifacts,
            page => page.TotalItems,
            (last, all) => last with { TotalItems = Math.Max(last.TotalItems, all.Count), SkippedItems = 0, TakenItems = all.Count, Artifacts = all });

        _output.Write(page, CliJsonContext.Default.ArtifactPage, FormatText);
        return ExitCodes.Success;
    }

    private static string FormatText(ArtifactPage page)
    {
        if (page.Artifacts.Count == 0)
        {
            return page.TotalItems == 0
                ? "No artifacts have been uploaded to this project."
                : string.Create(CultureInfo.InvariantCulture, $"No artifacts after skipping {page.SkippedItems} (the project has {page.TotalItems}).");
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
            + Paging.Describe(page.SkippedItems, page.Artifacts.Count, page.TotalItems, "artifact", "artifacts");
    }

    /// <summary>
    /// Shows the detected deployment type with the values of <c>--type</c>.
    /// </summary>
    private static string FormatType(string? detectedDeploymentType) => detectedDeploymentType switch
    {
        "ArtifactDeployment" => "artifact",
        "GitDeployment" => "git",
        _ => TextTable.Cell(detectedDeploymentType),
    };
}
