using System.Text.Json.Serialization;

namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// A Deployment, as returned when starting it and when getting its status (mapped from the generated model, see <see cref="CloudApiMapping" />), and as written with <c>--output json</c>.
/// </summary>
/// <remarks>
/// Response types use settable properties: the source-generated serializer sets missing init-only properties to <c>null</c> instead of keeping their defaults.
/// </remarks>
internal sealed record DeploymentResponse
{
    /// <summary>
    /// Gets the Artifact that was deployed (the one that was uploaded with <c>artifacts create</c>).
    /// </summary>
    [JsonPropertyOrder(-1)]
    public string? ArtifactId { get; set; }

    public string DeploymentId { get; set; } = string.Empty;

    public string? ProjectId { get; set; }

    public string? EnvironmentAlias { get; set; }

    public string DeploymentState { get; set; } = string.Empty;

    public IReadOnlyList<DeploymentStatusMessage> DeploymentStatusMessages { get; set; } = [];

    public DateTimeOffset? CreatedUtc { get; set; }

    public DateTimeOffset? CompletedUtc { get; set; }

    public DateTimeOffset? ModifiedUtc { get; set; }

    public bool? CloudRepositoryUpdated { get; set; }

    /// <summary>
    /// Gets a value indicating whether a swap into production was requested for this Deployment awaiting a swap (it's then being swapped).
    /// </summary>
    public bool SwapRequested { get; set; }

    public string? CommitMessage { get; set; }

    public string? SlotUrl { get; set; }

    public DateTimeOffset? SwapExpiresUtc { get; set; }

    public string? FailureReason { get; set; }

    [JsonIgnore]
    public bool IsCompleted => DeploymentStates.IsCompleted(DeploymentState);

    [JsonIgnore]
    public bool IsFailed => DeploymentStates.IsFailed(DeploymentState);

    [JsonIgnore]
    public bool IsTerminal => IsCompleted || IsFailed;

    /// <summary>
    /// Gets a value indicating whether the Deployment is in the deployment slot, waiting for a swap or reject (and not already being swapped).
    /// </summary>
    [JsonIgnore]
    public bool IsAwaitingSwap => DeploymentStates.IsAwaitingSwap(DeploymentState) && SwapRequested is false;
}
