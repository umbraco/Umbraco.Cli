using Umbraco.Cli.Cloud.Api.Generated.Models;

namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// Maps between the models generated from the Umbraco Cloud OpenAPI document and the CLI's own records, which are also its <c>--output json</c> contract,
/// so a change to the API breaks the build here rather than changing the CLI's output (see ADR 0011).
/// </summary>
internal static class CloudApiMapping
{
    public static ProjectDeploymentStartRequestBody ToBody(StartDeploymentRequest request) => new()
    {
        ArtifactId = request.ArtifactId,
        TargetEnvironmentAlias = request.TargetEnvironmentAlias,
        CommitMessage = request.CommitMessage,
        NoBuildAndRestore = request.NoBuildAndRestore,
        SkipVersionCheck = request.SkipVersionCheck,
        SkipPreserveUmbracoCloudJson = request.SkipPreserveUmbracoCloudJson,
        RunSchemaExtraction = request.RunSchemaExtraction,
        DeployToSlot = request.DeployToSlot,
        MaxSlotSwapWaitTimeMinutes = request.MaxSlotSwapWaitTimeMinutes,
        DockerImageTag = request.DockerImageTag,
    };

    public static ArtifactResponse ToArtifact(ProjectDeploymentArtifactModel artifact) => new()
    {
        ArtifactId = artifact.ArtifactId ?? string.Empty,
        FileName = artifact.FileName,
        BlobUrl = artifact.BlobUrl,
        FileSize = artifact.FileSize ?? 0,
        CreatedUtc = artifact.CreatedUtc,
        Description = artifact.Description,
        Version = artifact.Version,
        DetectedDeploymentType = artifact.DetectedDeploymentType,
    };

    public static DeploymentResponse ToDeployment(DeploymentResponseV2 deployment) => new()
    {
        DeploymentId = deployment.DeploymentId?.ToString() ?? string.Empty,
        ProjectId = deployment.ProjectId?.ToString(),
        EnvironmentAlias = deployment.EnvironmentAlias,
        // An unknown state (added to the API after this client was generated) is empty, so the CLI keeps waiting for a known terminal state
        DeploymentState = deployment.DeploymentState?.ToString() ?? string.Empty,
        DeploymentStatusMessages = deployment.DeploymentStatusMessages?
            .Select(message => new DeploymentStatusMessage { Message = message.Message ?? string.Empty, TimestampUtc = message.TimestampUtc ?? default })
            .ToList() ?? [],
        CreatedUtc = deployment.CreatedUtc,
        CompletedUtc = deployment.CompletedUtc,
        ModifiedUtc = deployment.ModifiedUtc,
        CloudRepositoryUpdated = deployment.CloudRepositoryUpdated ?? false,
        ArtifactId = deployment.ArtifactId,
        CommitMessage = deployment.CommitMessage,
        SlotUrl = deployment.SlotUrl,
        SwapExpiresUtc = deployment.SwapExpiresUtc,
        SwapRequested = deployment.SwapRequested ?? false,
        // An unknown reason (added to the API after this client was generated) is null, which counts as "may be live" (see SlotFailureReasons)
        FailureReason = deployment.FailureReason?.ToString(),
    };
}
