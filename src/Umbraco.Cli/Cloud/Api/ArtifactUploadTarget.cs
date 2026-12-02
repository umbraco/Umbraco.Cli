using System.Globalization;

namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// Where to upload the content of an Artifact, as given by the CI/CD API's upload URL endpoint.
/// </summary>
/// <remarks>
/// <see cref="UploadUri" /> carries its own write credential (a SAS token) until it expires, so it's never shown: <see cref="ToString" /> leaves it out.
/// </remarks>
internal sealed class ArtifactUploadTarget
{
    public ArtifactUploadTarget(string artifactId, Uri uploadUri, long? maxUploadBytes, DateTimeOffset? expiresOn = null)
    {
        ArtifactId = artifactId;
        UploadUri = uploadUri;
        MaxUploadBytes = maxUploadBytes;
        ExpiresOn = expiresOn;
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

    /// <summary>
    /// Gets when <see cref="UploadUri" /> expires, which is also the deadline for completing the upload, or <see langword="null" /> when Umbraco Cloud doesn't say.
    /// </summary>
    public DateTimeOffset? ExpiresOn { get; }

    /// <summary>
    /// The hint for an upload that wasn't completed before its URL expired.
    /// </summary>
    public const string ExpiredHint = "Umbraco Cloud only accepts the upload while its URL is valid (by default 60 minutes). Run the command again; if the upload is that slow, upload from a faster connection or make the artifact smaller.";

    /// <summary>
    /// Gets whether the upload URL has expired at <paramref name="now" />: Umbraco Cloud then refuses both the upload and completing it. <see langword="false" /> without an expiry.
    /// </summary>
    public bool HasExpired(DateTimeOffset now) => ExpiresOn is DateTimeOffset expiresOn && now >= expiresOn;

    /// <summary>
    /// Gets the message for an upload that failed after its URL expired, with <paramref name="failure" /> (what failed, without a trailing full stop) in brackets.
    /// </summary>
    public string FormatExpired(string? failure)
    {
        string expiresOn = ExpiresOn?.UtcDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "?";
        return $"The upload URL expired at {expiresOn} UTC, before the upload of the artifact was completed{(failure is null ? string.Empty : $" ({failure})")}.";
    }

    public override string ToString() => $"Upload of artifact {ArtifactId}";
}
