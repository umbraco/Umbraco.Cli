using Umbraco.Cli.Cloud.Api;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// An uploaded Artifact, as Umbraco Cloud stored it, and what deploying it needs.
/// </summary>
/// <param name="Response">The Artifact as Umbraco Cloud stored it (the result of <c>artifacts create</c>).</param>
/// <param name="SkipPreserveUmbracoCloudJson">Whether deploying it needs <c>--skip-preserve-umbraco-cloud-json</c>: source code (a Git deployment) without a <c>.umbraco</c> file,
/// which Umbraco Cloud needs to preserve its <c>umbraco-cloud.json</c>.</param>
internal sealed record UploadedArtifact(ArtifactResponse Response, bool SkipPreserveUmbracoCloudJson);
