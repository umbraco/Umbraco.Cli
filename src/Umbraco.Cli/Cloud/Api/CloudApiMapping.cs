using Umbraco.Cli.Cloud.Api.Generated.Models;
using Umbraco.Cli.Infrastructure;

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

    /// <summary>
    /// Maps a project's deployment type to <see cref="DeploymentTypes" />, the values an Artifact's <c>detectedDeploymentType</c> also has; <see langword="null" /> when it's unknown.
    /// </summary>
    public static string? ToDeploymentType(ProjectDeploymentTypeV2? deploymentType) => deploymentType switch
    {
        ProjectDeploymentTypeV2.GitDeployment => DeploymentTypes.Git,
        ProjectDeploymentTypeV2.ArtifactDeployment => DeploymentTypes.Artifact,
        _ => null,
    };

    /// <summary>
    /// Maps a project's Environments, in the order Umbraco Cloud sends them.
    /// </summary>
    public static ProjectEnvironmentList ToEnvironmentList(ProjectEnvironmentsResponseV2 response) => new()
    {
        ProjectId = response.ProjectId?.ToString(),
        DeploymentType = ToDeploymentType(response.DeploymentType),
        Environments = [.. (response.Environments ?? []).Select(environment => new ProjectEnvironment
        {
            Id = environment.Id?.ToString(),
            Alias = environment.Alias ?? string.Empty,
            DisplayName = environment.DisplayName,
            Type = environment.Type switch
            {
                EnvironmentTypeV2.Mainline => EnvironmentTypes.Mainline,
                EnvironmentTypeV2.Flexible => EnvironmentTypes.Flexible,
                _ => null,
            },
            NextEnvironmentId = environment.NextEnvironmentId?.ToString(),
            CanTarget = environment.CanTarget ?? false,
            LastCicdDeployment = environment.LastCicdDeployment is { } last
                ? new LastCicdDeployment { DeploymentId = last.DeploymentId?.ToString(), ArtifactId = last.ArtifactId, CompletedUtc = last.CompletedUtc }
                : null,
            DeploymentSlot = environment.DeploymentSlot is { } slot
                ? new DeploymentSlot
                {
                    SlotName = slot.SlotName,
                    PreviewUrl = slot.PreviewUrl,
                    Deployment = slot.Deployment is { } deployment
                        ? new DeploymentSlotDeployment
                        {
                            DeploymentId = deployment.DeploymentId?.ToString(),
                            ArtifactId = deployment.ArtifactId,
                            State = deployment.State?.ToString(),
                            CreatedUtc = deployment.CreatedUtc,
                            SwapExpiresUtc = deployment.SwapExpiresUtc,
                        }
                        : null,
                }
                : null,
        })],
    };

    /// <summary>
    /// Maps a project's configuration, keeping the variable names as Umbraco Cloud sends them (the last one wins when a name is repeated).
    /// </summary>
    /// <exception cref="CliException">A variable has no name.</exception>
    public static ProjectConfiguration ToProjectConfiguration(ProjectConfigurationResponseV2 response)
    {
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (EnvironmentVariableV2 variable in response.EnvironmentVariables ?? [])
        {
            // Never include the value in the message: it may be a secret
            if (string.IsNullOrWhiteSpace(variable.Name))
            {
                throw new CliException("Umbraco Cloud returned a configuration value without a name.");
            }

            variables[variable.Name] = variable.Value ?? string.Empty;
        }

        return new ProjectConfiguration(string.IsNullOrWhiteSpace(response.EnvironmentAlias) ? null : response.EnvironmentAlias, variables);
    }

    public static ArtifactPage ToArtifactPage(ProjectDeploymentArtifactModelProjectDeploymentPagedResponse page) => new()
    {
        ProjectId = page.ProjectId?.ToString(),
        TotalItems = page.TotalItems ?? 0,
        SkippedItems = page.SkippedItems ?? 0,
        TakenItems = page.TakenItems ?? 0,
        // The blob URL is left out: the public API returns it without a SAS token, so it can't be used to download the Artifact
        Artifacts = page.Data?.Select(artifact => ToArtifact(artifact) with { BlobUrl = null }).ToList() ?? [],
    };

    public static DeploymentPage ToDeploymentPage(ProjectDeploymentSlimDeploymentDtoProjectDeploymentPagedResponse page) => new()
    {
        ProjectId = page.ProjectId?.ToString(),
        TotalItems = page.TotalItems ?? 0,
        SkippedItems = page.SkippedItems ?? 0,
        TakenItems = page.TakenItems ?? 0,
        Deployments = page.Data?.Select(deployment => new DeploymentSummary
        {
            DeploymentId = deployment.Id?.ToString() ?? string.Empty,
            ArtifactId = deployment.ArtifactId,
            EnvironmentAlias = deployment.TargetEnvironmentAlias,
            DeploymentState = deployment.State ?? string.Empty,
            CreatedUtc = deployment.CreatedUtc,
            CompletedUtc = deployment.CompletedUtc,
            ModifiedUtc = deployment.ModifiedUtc,
            CloudRepositoryUpdated = deployment.CloudRepositoryUpdated,
        }).ToList() ?? [],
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
        CloudRepositoryUpdated = deployment.CloudRepositoryUpdated,
        ArtifactId = deployment.ArtifactId,
        CommitMessage = deployment.CommitMessage,
        SlotUrl = deployment.SlotUrl,
        SwapExpiresUtc = deployment.SwapExpiresUtc,
        SwapRequested = deployment.SwapRequested ?? false,
        // An unknown reason (added to the API after this client was generated) is null, which counts as "may be live" (see SlotFailureReasons)
        FailureReason = deployment.FailureReason?.ToString(),
    };
}
