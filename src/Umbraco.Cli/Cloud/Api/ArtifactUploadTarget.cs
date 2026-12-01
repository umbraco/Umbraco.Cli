namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// Where to upload the content of an Artifact, as given by the CI/CD API's upload URL endpoint.
/// </summary>
/// <remarks>
/// <see cref="UploadUri" /> carries its own write credential (a SAS token) until it expires, so it's never shown: <see cref="ToString" /> leaves it out.
/// </remarks>
internal sealed class ArtifactUploadTarget
{
    public ArtifactUploadTarget(string artifactId, Uri uploadUri, long? maxUploadBytes)
    {
        ArtifactId = artifactId;
        UploadUri = uploadUri;
        MaxUploadBytes = maxUploadBytes;
    }

    /// <summary>
    /// Gets the ID of the Artifact, to complete the upload with.
    /// </summary>
    public string ArtifactId { get; }

    /// <summary>
    /// Gets the Azure Blob Storage URL to upload the content to (a credential).
    /// </summary>
    public Uri UploadUri { get; }

    /// <summary>
    /// Gets the largest Artifact, in bytes, that Umbraco Cloud completes, or <see langword="null" /> when it doesn't say.
    /// </summary>
    public long? MaxUploadBytes { get; }

    public override string ToString() => $"Upload of artifact {ArtifactId}";
}
