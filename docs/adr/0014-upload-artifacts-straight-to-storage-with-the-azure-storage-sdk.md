# Upload Artifacts straight to storage with the Azure Storage SDK

The CLI uploads Artifacts through the CI/CD API v3 instead of `POST v2/projects/{projectId}/deployments/artifacts`, which took the zip through the API (and Azure API Management in front of it), so an Artifact was limited to 256 MiB. The v3 upload is three steps:

1. `POST v3/projects/{projectId}/deployments/artifacts/upload-url` returns the Artifact's ID, a short-lived URL to upload it to, when that URL expires (`expiresOn`, also the deadline for step 3), and the largest Artifact Umbraco Cloud completes (`maxUploadBytes`, 2 GiB).
2. The zip is uploaded to that URL: an Azure Blob Storage block blob, with a write-only SAS token for that one blob, valid for 60 minutes by default (`DefaultUploadSasExpiry` in the Update service of Umbraco.Cloud.Deployment).
3. `POST v3/projects/{projectId}/deployments/artifacts/{artifactId}/complete` with the zip's MD5 hash (`contentMd5`). Umbraco Cloud reads the uploaded Artifact back, checks its size, hash and deployment type, and only then makes it deployable.

Steps 1 and 3 are generated with Kiota like the other endpoints (ADR 0011). Step 2 uses the Azure Storage SDK (`Azure.Storage.Blobs`, `ArtifactStorageClient`): it uploads a zip larger than one block of 8 MiB as blocks, four at a time, from the file on disk (Put Block), then commits them (Put Block List), and retries each request on its own. The SDK sends its requests through the `HttpClient` from `IHttpClientFactory`, so tests use the same fake handler as for the API.

`ArtifactUploader` checks the zip against 2 GiB while zipping (and a `--file` zip before anything else), calculates its MD5 hash before requesting the upload URL (so the hashing takes no time from the URL's 60 minutes), and checks it against `maxUploadBytes` before uploading. Starting and completing the upload are retried on transient failures, as both are safe to repeat: an upload that's never completed leaves nothing to deploy, and completing a completed upload with the same hash succeeds again. Completing has a longer timeout (5 minutes, the default of a request forwarded by Azure API Management), as Umbraco Cloud reads the whole Artifact back.

The upload URL is a credential. It's never shown: `ArtifactUploadTarget.ToString()` leaves it out, errors from storage only give the status code and Azure's error code (the SDK's exceptions, which the CLI would show with `--verbose`, aren't passed on), and the SDK's logging and tracing are turned off. The CI/CD API key is never sent to storage.

## Considered Options

- **Upload the blocks with `HttpClient` ourselves**: no new package, and the CLI keeps sending every request itself, as ADR 0011 decided for the API. But the CLI would own Azure Storage's protocol (block IDs of equal length, the block list's XML, the storage service version and its error responses) and its retries per block. The endpoint's own documentation points clients at an Azure Storage SDK, and the CLI is expected to use more of Azure Storage later.
- **Keep the v2 upload**: one request instead of three, but limited to 256 MiB and to the request time limits of the API. The CLI isn't on nuget.org yet, so nothing depends on it, and there's no fallback to it.

## Consequences

- The CLI depends on `Azure.Storage.Blobs`, and with it on Azure.Core, System.ClientModel, Microsoft.Identity.Client (MSAL, which Azure.Core depends on, though the CLI authenticates with the SAS token only), Apache.Arrow and more `Microsoft.Extensions.*` packages: 14 more assemblies, and about 5 MB more (from 18 to 23 MB of assemblies). A trimmed publish of the CLI gives no trim warnings with it.
- The SDK has its own retry policy (5 retries, exponential from 1 to 30 seconds) and per-request timeout, separate from the CLI's retries of API requests. The timeout is 10 minutes rather than the SDK's 100 seconds, which would need about 2.7 Mbps for four blocks of 8 MiB at a time.
- A retried request to complete the upload can overlap one Umbraco Cloud is still completing, and then gets a 409 although the upload may be completed. So a 409 after a retry says the artifact may be completed and how to find out, rather than that the upload failed.
- A network that only allows the CI/CD API must also allow HTTPS to Umbraco Cloud's storage, as the README says.
- An upload to storage that fails, or a 409 from completing the upload, after `expiresOn` (by the CLI's clock) is reported as the upload URL having expired, with a hint that the upload was too slow, rather than as storage's 403 or a generic refusal. The CLI doesn't warn beforehand that an upload won't finish in time, as it only learns the upload speed while uploading.
- A refused upload (422) carries a `reason`, which says what to do next: `ContentMismatch` (the uploaded content doesn't match `contentMd5`) says to run the command again; `DeploymentTypeMismatch` (on a project that deploys published output, the Artifact isn't the output of `dotnet publish`) says what to deploy instead, as the same Artifact is refused again. A 422 without a reason, or with one added after this CLI, says to run the command again, as the API documents for it.
