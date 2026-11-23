# Generate the Umbraco Cloud API client with Kiota from a copy of the public OpenAPI document

The CLI's requests to the Umbraco Cloud CI/CD API and their models are generated with [Kiota](https://learn.microsoft.com/openapi/kiota/) from a copy of the API's public OpenAPI document, so the CLI stays in step with the API as endpoints are added and changed. The document is `swagger-public.json` in the Umbraco.Cloud.Project repository, generated from the Deployment API and imported as the definition of the public API in Azure API Management. It only describes the public endpoints, so the copy in this repository, `src/Umbraco.Cli/Cloud/Api/umbraco-cloud-api.json`, makes nothing public that isn't already. The generated code is in `src/Umbraco.Cli/Cloud/Api/Generated` (only the `/v2` endpoints, as internal types), and is regenerated with the `GenerateCloudApiClient` MSBuild target rather than edited: the build pipeline fails when the generated code doesn't match the copy. Whether the copy still matches the API isn't checked here: this repository is public, so its pipeline gets no access to Umbraco Cloud's repositories or builds. Instead, a check on the Umbraco Cloud side, comparing its document with the public copy here, is to be added once this repository is public; until then, the copy is updated by hand when the API changes.

`CloudApiClient` uses the generated request builders to create the requests (paths, query parameters and JSON bodies) and the generated models to read the responses, but sends the requests itself, with the `HttpClient` from `IHttpClientFactory`. So the CLI still decides what's retried (getting a deployment's status, never starting a deployment or uploading), the timeouts, and the error messages and hints, and the CI/CD API key is added to each request, never logged. Two parts stay hand-written:

- **Uploading an Artifact**: Kiota builds a multipart body in memory before sending it (a 200 MB zip took 912 MB of allocations, and progress would report reading the file rather than uploading it), so the zip file is streamed with `MultipartFormDataContent`. Only its URL comes from the generated code, and the response is read into the generated model.
- **The local development values** (ADR 0010): the endpoint isn't in the document yet.
- 

The generated models are mapped to the CLI's own records (`DeploymentResponse`, `ArtifactResponse`) in `CloudApiMapping`. The records are also the CLI's `--output json` contract, so a change to the API breaks the build in the mapping instead of changing the CLI's output. The generated code takes project and deployment IDs as GUIDs, so the CLI rejects an ID that isn't one with a usage error before sending anything.

## Considered Options

- **Keep the hand-written client and test it against the document**: least code, but adding or changing an endpoint stays manual, so the CLI drifts from the API.
- **Ship a client package from Umbraco.Cloud.Project**: the existing `Umbraco.Cloud.Project.Deployment.Client` is NSwag-generated for netstandard2.0 with reflection-based `System.Text.Json` (not trim-safe), is generated from the internal document, and is published to an internal feed that contributors to this public repository can't restore from. A public package would also be another public API to version.
- **Host the document and generate from a URL**: the Deployment API serves its documents, but not in production, and API Management doesn't publish it; a copy in the repository also keeps builds reproducible.
- **NSwag or Refitter**: their clients serialize with reflection-based `System.Text.Json` or Refit, which aren't trim-safe. Kiota's models read and write JSON through generated code, and Kiota's packages trim without warnings once EventSource support is off (below).

## Consequences

- The CLI depends on Microsoft.Kiota.Abstractions, Http.HttpClientLibrary, Serialization.Json and Serialization.Multipart. Their serializers depend on Microsoft.IO.RecyclableMemoryStream, whose EventSource logging isn't trim-safe, so the CLI sets `EventSourceSupport` to `false`: EventSource-based tracing (such as `dotnet-trace` events from the runtime) isn't available for the CLI.
- Regenerating the client after an API change gives compile errors in `CloudApiMapping` (or in `CloudApiClient`) where the CLI must be updated.
- Kiota matches JSON property names by their exact case, where the hand-written client ignored case. The API writes camelCase names (as in its OpenAPI document), so this only matters if it stops doing so. Enum values, such as deployment states, are still matched ignoring case.
- A deployment state added to the API after the client was generated reads as an empty state, so the CLI keeps waiting for a known final state, as it would for an unknown state before.
- Until the check on the Umbraco Cloud side exists, an API change isn't detected automatically: the CLI keeps working against the endpoints it was generated for, but new endpoints and fields only reach it when the copy is updated.
