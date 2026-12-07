using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Kiota.Abstractions;
using Microsoft.Kiota.Abstractions.Authentication;
using Microsoft.Kiota.Abstractions.Serialization;
using Microsoft.Kiota.Http.HttpClientLibrary;
using Microsoft.Kiota.Serialization.Json;
using Umbraco.Cli.Cloud.Api.Generated;
using Umbraco.Cli.Cloud.Api.Generated.Models;
using Umbraco.Cli.Cloud.Api.Generated.V2.Projects.Item;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Api;

/// <inheritdoc />
/// <remarks>
/// The requests and models are generated with Kiota from the Umbraco Cloud OpenAPI document (in <c>Generated</c>), but this client sends the requests itself,
/// so it decides what's retried, how long requests may take, how an upload is streamed and what the errors say (see ADR 0011).
/// </remarks>
internal sealed class CloudApiClient : ICloudApiClient
{
    public const string ApiKeyHeaderName = "Umbraco-Cloud-Api-Key";

    public const string DefaultBaseAddress = "https://api.cloud.umbraco.com/";

    /// <summary>
    /// The title of the problem the configuration endpoint answers with when the project has no environment with the alias asked for.
    /// </summary>
    private const string EnvironmentNotFoundTitle = "Environment was not found";

    /// <summary>
    /// The hint for an upload that can't be completed: running the command again uploads the artifact under a new upload URL.
    /// </summary>
    private const string UploadAgainHint = "Run the command again to upload the artifact again.";

    /// <summary>
    /// Gets the base address of the API: the default, or an override that must use HTTPS (HTTP only for localhost), because every request carries the API key.
    /// </summary>
    public static Uri GetBaseAddress(string? overrideUrl, string variable)
    {
        if (string.IsNullOrEmpty(overrideUrl))
        {
            return new Uri(DefaultBaseAddress);
        }

        if (Uri.TryCreate(overrideUrl.TrimEnd('/') + "/", UriKind.Absolute, out Uri? uri) is false
            || (uri.Scheme != Uri.UriSchemeHttps && (uri.Scheme != Uri.UriSchemeHttp || uri.IsLoopback is false)))
        {
            throw new UsageException($"{variable} must be an absolute HTTPS URL (HTTP only for localhost), because the API key is sent with every request.");
        }

        return uri;
    }

    public const int MaxPollAttempts = 5;

    private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(25);

    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(60);

    private static readonly JsonParseNodeFactory ParseNodeFactory = new();

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly IReporter _reporter;
    private readonly HttpClientRequestAdapter _requestAdapter;
    private readonly UmbracoCloudApi _api;

    public CloudApiClient(HttpClient httpClient, TimeProvider timeProvider, IReporter reporter)
    {
        _httpClient = httpClient;
        _timeProvider = timeProvider;
        _reporter = reporter;

        // The adapter only builds the requests (the API key is added per request, as the credentials are passed to each call)
        _requestAdapter = new HttpClientRequestAdapter(new AnonymousAuthenticationProvider(), httpClient: httpClient)
        {
            BaseUrl = httpClient.BaseAddress?.ToString().TrimEnd('/'),
        };
        _api = new UmbracoCloudApi(_requestAdapter);
    }

    /// <summary>
    /// Gets the timeout of requests other than uploads (settable for tests).
    /// </summary>
    internal TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(100);

    /// <summary>
    /// Gets the timeout of completing an upload, which takes longer than other requests: Umbraco Cloud reads the whole Artifact back to check its checksum
    /// (settable for tests). It's the default timeout of a request forwarded by Azure API Management, in front of the API.
    /// </summary>
    internal TimeSpan CompleteTimeout { get; init; } = TimeSpan.FromMinutes(5);

    public async Task<ArtifactUploadTarget> CreateArtifactUploadAsync(CloudCredentials credentials, string? description, string? version, CancellationToken cancellationToken)
    {
        // Safe to retry: an upload that's never completed leaves nothing to deploy, and Umbraco Cloud clears it when its upload URL expires
        ArtifactUploadUrlModel model = await SendIdempotentAsync(
            () => ProjectV3(credentials).Deployments.Artifacts.UploadUrl.ToPostRequestInformation(
                new ProjectDeploymentCreateArtifactUploadUrlV3RequestBody { Description = description, Version = version }),
            credentials,
            ArtifactUploadUrlModel.CreateFromDiscriminatorValue,
            "starting the upload",
            RequestTimeout,
            mapError: null,
            cancellationToken);

        // The upload URL is a credential, so it's never part of an error message
        if (string.IsNullOrEmpty(model.ArtifactId)
            || Uri.TryCreate(model.UploadUri, UriKind.Absolute, out Uri? uploadUri) is false
            || (uploadUri.Scheme != Uri.UriSchemeHttps && (uploadUri.Scheme != Uri.UriSchemeHttp || uploadUri.IsLoopback is false)))
        {
            throw new CliException("Umbraco Cloud didn't return an artifact ID and an HTTPS URL to upload the artifact to.");
        }

        return new ArtifactUploadTarget(model.ArtifactId, uploadUri, model.MaxUploadBytes, model.ExpiresOn);
    }

    public async Task<ArtifactResponse> CompleteArtifactUploadAsync(CloudCredentials credentials, ArtifactUploadTarget upload, string contentMd5, CancellationToken cancellationToken)
    {
        // Safe to retry: a completed upload is completed again with the same checksum, so a lost response doesn't fail the upload. A retry that overlaps
        // a request Umbraco Cloud is still completing gets a 409 instead, so a 409 after a retry doesn't say the upload failed
        ProjectDeploymentArtifactModel artifact = await SendIdempotentAsync(
            () => ProjectV3(credentials).Deployments.Artifacts[upload.ArtifactId].Complete.ToPostRequestInformation(
                new ProjectDeploymentCompleteArtifactUploadV3RequestBody { ContentMd5 = contentMd5 }),
            credentials,
            ProjectDeploymentArtifactModel.CreateFromDiscriminatorValue,
            "completing the upload",
            CompleteTimeout,
            (statusCode, problem, retried) => statusCode switch
            {
                // A repeated request overlapping one Umbraco Cloud was still completing gets a 409 once the first has moved the upload, so it may be completed
                HttpStatusCode.Conflict when retried => new CloudApiException(
                    statusCode,
                    $"Umbraco Cloud refused a repeated request to complete the upload of artifact {upload.ArtifactId}{FormatProblem(problem)}, but the first request may have completed it.",
                    $"Deploy it with --artifact-id {upload.ArtifactId}: Umbraco Cloud refuses an artifact whose upload wasn't completed. If it's refused, run the command again to upload the artifact again."),

                // The upload took longer than its URL is valid for, which is also the deadline for completing it
                HttpStatusCode.Conflict when upload.HasExpired(_timeProvider.GetUtcNow()) => new CloudApiException(
                    statusCode,
                    upload.FormatExpired(GetProblemText(problem)),
                    ArtifactUploadTarget.ExpiredHint),

                // The upload window closed, or the content changed or was never fully written: completing it again can't succeed
                HttpStatusCode.Conflict => new CloudApiException(
                    statusCode,
                    $"{GetProblemText(problem) ?? "Umbraco Cloud can no longer complete the upload of the artifact (409 Conflict)"}.",
                    UploadAgainHint),

                HttpStatusCode.UnprocessableEntity => CreateRefusedException(statusCode, problem),
                HttpStatusCode.RequestEntityTooLarge => new CloudApiException(statusCode, $"Umbraco Cloud refused the uploaded artifact, as it's too large{FormatProblem(problem)}."),
                _ => null,
            },
            cancellationToken);
        return CloudApiMapping.ToArtifact(artifact);
    }

    /// <summary>
    /// Gives the error for an uploaded Artifact Umbraco Cloud refused (422), by the <c>reason</c> it gives (<c>ArtifactUploadRefusalReasons</c> in the Update service
    /// of Umbraco.Cloud.Deployment). A refusal without a reason, or with one added after this CLI, is handled by uploading again under a new upload URL, as the
    /// API documents.
    /// </summary>
    private static CloudApiException CreateRefusedException(HttpStatusCode statusCode, ProblemDetails? problem)
    {
        string? reason = problem?.AdditionalData.TryGetValue("reason", out object? value) is true ? value as string : null;
        return reason switch
        {
            // The artifact is left uncompleted, but uploading it again needs the CLI to run again: it doesn't keep the upload URL
            "ContentMismatch" => new CloudApiException(
                statusCode,
                $"The artifact Umbraco Cloud received doesn't match the file that was uploaded{FormatProblem(problem)}.",
                "Run the command again to upload the artifact again. If it keeps failing, check that nothing changes the file while it's being uploaded."),

            // The upload is closed, and the same artifact is refused again
            "DeploymentTypeMismatch" => new CloudApiException(
                statusCode,
                $"Umbraco Cloud refused the artifact, as it isn't the kind of deployment the project takes{FormatProblem(problem)}.",
                "A project that deploys published output needs the output of dotnet publish, with Umbraco.Core.dll at its root: upload the project with artifacts create --project, the publish folder with --path, or a zip of it with --file."),

            _ => new CloudApiException(statusCode, $"Umbraco Cloud refused the uploaded artifact{FormatProblem(problem)}.", UploadAgainHint),
        };
    }

    public async Task<ArtifactPage> ListArtifactsAsync(CloudCredentials credentials, int skip, int take, CancellationToken cancellationToken)
    {
        RequestInformation requestInformation = Project(credentials).Deployments.Artifacts.ToGetRequestInformation(configuration =>
        {
            configuration.QueryParameters.Skip = skip;
            configuration.QueryParameters.Take = take;
        });

        using HttpRequestMessage request = await CreateRequestAsync(requestInformation, credentials, cancellationToken);
        using HttpResponseMessage response = await SendWithTimeoutAsync(request, "listing the artifacts", cancellationToken);
        ProjectDeploymentArtifactModelProjectDeploymentPagedResponse page = await ReadAsync(
            response,
            ProjectDeploymentArtifactModelProjectDeploymentPagedResponse.CreateFromDiscriminatorValue,
            cancellationToken);
        return CloudApiMapping.ToArtifactPage(page);
    }

    public async Task<ArtifactResponse> GetArtifactAsync(CloudCredentials credentials, string artifactId, CancellationToken cancellationToken)
    {
        // Umbraco Cloud mints Artifact IDs as GUIDs, and the endpoint only accepts one. Parsing it also keeps an empty value, '.' or '..' out of the URL,
        // where they'd reach the list of artifacts or deployments
        Guid id = ParseId(artifactId, "artifact ID", ArtifactIdHint);

        // Safe to retry: getting an Artifact changes nothing. The API answers 404 alike for an unknown project, an unknown Artifact and an uncompleted upload
        ProjectDeploymentArtifactModel artifact = await SendIdempotentAsync(
            () => Project(credentials).Deployments.Artifacts[id.ToString()].ToGetRequestInformation(),
            credentials,
            ProjectDeploymentArtifactModel.CreateFromDiscriminatorValue,
            "getting the artifact",
            RequestTimeout,
            (statusCode, problem, _) => statusCode == HttpStatusCode.NotFound
                ? new CloudApiException(
                    statusCode,
                    $"No completed artifact {id} was found in Umbraco Cloud project {credentials.ProjectId}{FormatProblem(problem)}.",
                    $"{ArtifactIdHint} Check the project ID (--project-id or {CloudCredentialsResolver.ProjectIdVariable}).")
                : null,
            cancellationToken);

        // The blob URL is left out: the public API returns it without a SAS token, so it can't be used to download the Artifact
        return CloudApiMapping.ToArtifact(artifact) with { BlobUrl = null };
    }

    public async Task<DeploymentResponse> StartDeploymentAsync(CloudCredentials credentials, StartDeploymentRequest request, CancellationToken cancellationToken)
    {
        RequestInformation requestInformation = Project(credentials).Deployments.ToPostRequestInformation(CloudApiMapping.ToBody(request));
        using HttpRequestMessage message = await CreateRequestAsync(requestInformation, credentials, cancellationToken);

        using CancellationTokenSource timeout = CreateTimeout(cancellationToken);
        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(message, timeout.Token);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested is false)
        {
            // Not retried: the request may have reached Umbraco Cloud, and a retry could queue a second deployment
            throw new CliException(
                $"Umbraco Cloud didn't respond within {RequestTimeout.TotalSeconds:0} seconds to starting the deployment; it may have started anyway.",
                ExitCodes.Error,
                "Check the deployments of the project in the Umbraco Cloud Portal before trying again.",
                exception);
        }

        using HttpResponseMessage ownedResponse = response;
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            ProblemDetails? problem = await TryReadProblemAsync(response, cancellationToken);
            throw new CloudApiException(
                response.StatusCode,
                $"The deployment could not be started, because another deployment is in progress{FormatProblem(problem)}.",
                "Wait for the running deployment to finish, then try again.");
        }

        DeploymentResponseV2 deployment = await ReadAsync(response, DeploymentResponseV2.CreateFromDiscriminatorValue, cancellationToken);
        return CloudApiMapping.ToDeployment(deployment);
    }

    public Task<DeploymentResponse> SwapDeploymentAsync(CloudCredentials credentials, SlotDecisionRequest request, CancellationToken cancellationToken)
        => SendSlotDecisionAsync(credentials, Project(credentials).Deployments.Swap.ToPostRequestInformation(ToBody(request)), "swap", request.TargetEnvironmentAlias, cancellationToken);

    public Task<DeploymentResponse> RejectDeploymentAsync(CloudCredentials credentials, SlotDecisionRequest request, CancellationToken cancellationToken)
        => SendSlotDecisionAsync(credentials, Project(credentials).Deployments.Reject.ToPostRequestInformation(ToBody(request)), "reject", request.TargetEnvironmentAlias, cancellationToken);

    public async Task<DeploymentResponse> GetDeploymentAsync(CloudCredentials credentials, string deploymentId, DateTimeOffset? lastModifiedUtc, CancellationToken cancellationToken)
    {
        Guid id = ParseId(deploymentId, "deployment ID", "Use the ID of a deployment of the project, as shown when it was started.");
        RequestInformation requestInformation = Project(credentials).Deployments[id].ToGetRequestInformation(configuration =>
            configuration.QueryParameters.LastModifiedUtc = lastModifiedUtc?.ToUniversalTime());

        for (int attempt = 1; ; attempt++)
        {
            TimeSpan? retryAfter;
            string failure;
            try
            {
                using HttpRequestMessage request = await CreateRequestAsync(requestInformation, credentials, cancellationToken);
                using CancellationTokenSource timeout = CreateTimeout(cancellationToken);
                using HttpResponseMessage response = await _httpClient.SendAsync(request, timeout.Token);
                if (IsTransient(response.StatusCode) is false || attempt == MaxPollAttempts)
                {
                    DeploymentResponseV2 deployment = await ReadAsync(response, DeploymentResponseV2.CreateFromDiscriminatorValue, cancellationToken);
                    return CloudApiMapping.ToDeployment(deployment);
                }

                retryAfter = GetRetryAfter(response);
                failure = $"HTTP {(int)response.StatusCode}";
            }
            catch (Exception exception) when (IsTransient(exception, cancellationToken))
            {
                if (attempt == MaxPollAttempts)
                {
                    throw new CliException($"Could not get the status of deployment {deploymentId}: {exception.Message}", ExitCodes.Error, innerException: exception);
                }

                retryAfter = null;
                failure = exception.Message;
            }

            // Honour Retry-After, but never sleep so long that the wait's own timeout is overshot by much
            TimeSpan delay = retryAfter is TimeSpan requested ? (requested > MaxRetryAfter ? MaxRetryAfter : requested) : GetBackoff(attempt);
            _reporter.Verbose($"Getting the deployment status failed ({failure}), retrying in {delay.TotalSeconds:0} seconds (attempt {attempt} of {MaxPollAttempts}).");
            await Task.Delay(delay, _timeProvider, cancellationToken);
        }
    }

    public async Task<DeploymentPage> ListDeploymentsAsync(CloudCredentials credentials, int skip, int take, string? environmentAlias, bool includeActive, CancellationToken cancellationToken)
    {
        RequestInformation requestInformation = Project(credentials).Deployments.ToGetRequestInformation(configuration =>
        {
            // Umbraco Cloud includes Deployments that changed nothing by default too, but the CLI shows them as such, so it doesn't rely on the default
            configuration.QueryParameters.Includenulldeployments = true;
            configuration.QueryParameters.Skip = skip;
            configuration.QueryParameters.Take = take;
            configuration.QueryParameters.TargetEnvironmentAlias = string.IsNullOrEmpty(environmentAlias) ? null : environmentAlias;
            configuration.QueryParameters.IncludeActive = includeActive ? true : null;
        });

        using HttpRequestMessage request = await CreateRequestAsync(requestInformation, credentials, cancellationToken);
        using HttpResponseMessage response = await SendWithTimeoutAsync(request, "listing the deployments", cancellationToken);
        ProjectDeploymentSlimDeploymentDtoProjectDeploymentPagedResponse page = await ReadAsync(
            response,
            ProjectDeploymentSlimDeploymentDtoProjectDeploymentPagedResponse.CreateFromDiscriminatorValue,
            cancellationToken);
        return CloudApiMapping.ToDeploymentPage(page);
    }

    public async Task<string?> GetLatestDeploymentIdAsync(CloudCredentials credentials, string? environmentAlias, bool includeActive, CancellationToken cancellationToken)
    {
        // Deployments are listed newest first
        DeploymentPage page = await ListDeploymentsAsync(credentials, skip: 0, take: 1, environmentAlias, includeActive, cancellationToken);
        return page.Deployments.FirstOrDefault()?.DeploymentId is { Length: > 0 } id ? id : null;
    }

    public async Task<string?> GetDeploymentTypeAsync(CloudCredentials credentials, CancellationToken cancellationToken)
        => CloudApiMapping.ToDeploymentType((await GetEnvironmentsAsync(credentials, cancellationToken)).DeploymentType);

    public async Task<ProjectEnvironmentList> ListEnvironmentsAsync(CloudCredentials credentials, CancellationToken cancellationToken)
        => CloudApiMapping.ToEnvironmentList(await GetEnvironmentsAsync(credentials, cancellationToken));

    public async Task<ProjectConfiguration> GetConfigurationAsync(CloudCredentials credentials, string? environmentAlias, CancellationToken cancellationToken)
    {
        RequestInformation requestInformation = Project(credentials).Configuration.ToGetRequestInformation(config => config.QueryParameters.EnvironmentAlias = environmentAlias);
        using HttpRequestMessage request = await CreateRequestAsync(requestInformation, credentials, cancellationToken);
        using HttpResponseMessage response = await SendWithTimeoutAsync(request, "getting the configuration", cancellationToken);

        // The API answers 404 for an alias the project doesn't have (as well as for an unknown project, or one without a mainline environment)
        ProjectConfigurationResponseV2 configuration = await ReadAsync(
            response,
            ProjectConfigurationResponseV2.CreateFromDiscriminatorValue,
            cancellationToken,
            (statusCode, problem) => statusCode != HttpStatusCode.NotFound
                ? null
                : environmentAlias is not null && problem?.Title == EnvironmentNotFoundTitle
                    ? new UsageException(
                        $"Umbraco Cloud project {credentials.ProjectId} has no environment '{environmentAlias}'.",
                        "Check the alias of the environment in the Umbraco Cloud Portal.")
                    : new CloudApiException(
                        statusCode,
                        $"Umbraco Cloud responded 404 Not Found{FormatProblem(problem)}.",
                        environmentAlias is null
                            ? $"Check the project ID (--project-id or {CloudCredentialsResolver.ProjectIdVariable}); a project without a mainline environment needs --environment."
                            : $"Check the project ID (--project-id or {CloudCredentialsResolver.ProjectIdVariable})."));
        return CloudApiMapping.ToProjectConfiguration(configuration);
    }

    /// <summary>
    /// Gets the project's Environments and deployment type (<c>GET /v2/projects/{projectId}/environments</c>).
    /// </summary>
    private async Task<ProjectEnvironmentsResponseV2> GetEnvironmentsAsync(CloudCredentials credentials, CancellationToken cancellationToken)
    {
        RequestInformation requestInformation = Project(credentials).Environments.ToGetRequestInformation();
        using HttpRequestMessage request = await CreateRequestAsync(requestInformation, credentials, cancellationToken);
        using HttpResponseMessage response = await SendWithTimeoutAsync(request, "getting the environments", cancellationToken);
        return await ReadAsync(response, ProjectEnvironmentsResponseV2.CreateFromDiscriminatorValue, cancellationToken);
    }

    /// <summary>
    /// Gets the delay before the next attempt: 5 seconds, doubling, up to the 25 second poll interval.
    /// </summary>
    internal static TimeSpan GetBackoff(int attempt)
    {
        double seconds = InitialRetryDelay.TotalSeconds * Math.Pow(2, attempt - 1);
        return TimeSpan.FromSeconds(Math.Min(seconds, MaxRetryDelay.TotalSeconds));
    }

    private static bool IsTransient(HttpStatusCode statusCode) => statusCode == HttpStatusCode.TooManyRequests || (int)statusCode >= 500;

    private static bool IsTransient(Exception exception, CancellationToken cancellationToken)
        => exception is HttpRequestException || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested is false);

    private static Guid ParseProjectId(CloudCredentials credentials)
        => ParseId(
            credentials.ProjectId,
            "project ID",
            $"Use the project ID from the Umbraco Cloud Portal (Configuration > CI/CD Flow), with --project-id or {CloudCredentialsResolver.ProjectIdVariable}.");

    private static SlotDecisionBody ToBody(SlotDecisionRequest request) => new()
    {
        TargetEnvironmentAlias = request.TargetEnvironmentAlias,
        DeploymentId = request.DeploymentId is null ? null : ParseId(request.DeploymentId, "deployment ID", "Use the ID of the deployment awaiting a swap, as shown when it was started."),
    };

    /// <summary>
    /// Sends a swap or reject once: like starting a deployment, it's never retried, as a request that reached Umbraco Cloud may have been accepted.
    /// </summary>
    private async Task<DeploymentResponse> SendSlotDecisionAsync(CloudCredentials credentials, RequestInformation requestInformation, string decision, string environmentAlias, CancellationToken cancellationToken)
    {
        using HttpRequestMessage message = await CreateRequestAsync(requestInformation, credentials, cancellationToken);
        using CancellationTokenSource timeout = CreateTimeout(cancellationToken);
        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(message, timeout.Token);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested is false)
        {
            throw new CliException(
                $"Umbraco Cloud didn't respond within {RequestTimeout.TotalSeconds:0} seconds to the {decision}; it may have been accepted anyway.",
                ExitCodes.Error,
                $"Run 'umbraco cloud deployments status -e {environmentAlias}' to check.",
                exception);
        }

        using HttpResponseMessage ownedResponse = response;
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            ProblemDetails? problem = await TryReadProblemAsync(response, cancellationToken);
            string detail = GetProblemText(problem) ?? $"Umbraco Cloud refused the {decision} (409 Conflict)";
            throw new CloudApiException(response.StatusCode, $"{detail}.");
        }

        DeploymentResponseV2 deployment = await ReadAsync(response, DeploymentResponseV2.CreateFromDiscriminatorValue, cancellationToken);
        return CloudApiMapping.ToDeployment(deployment);
    }

    private const string ArtifactIdHint = "Run 'umbraco cloud artifacts list' to see the IDs of the project's artifacts.";

    private static Guid ParseId(string value, string name, string hint)
        => Guid.TryParse(value, out Guid id) ? id : throw new UsageException($"'{value}' isn't a valid {name}: Umbraco Cloud IDs are GUIDs.", hint);

    private static string FormatProblem(ProblemDetails? problem)
        => GetProblemText(problem) is string text ? $" ({text})" : string.Empty;

    /// <summary>
    /// Gets the detail of a problem, or its title when the detail is blank, without a trailing full stop; <c>null</c> when both are blank.
    /// </summary>
    private static string? GetProblemText(ProblemDetails? problem)
    {
        string? text = string.IsNullOrWhiteSpace(problem?.Detail) ? problem?.Title : problem?.Detail;
        string? trimmed = text?.Trim().TrimEnd('.');
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static async Task<ProblemDetails?> TryReadProblemAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadModelAsync(response, ProblemDetails.CreateFromDiscriminatorValue, cancellationToken);
        }
        catch (JsonException)
        {
            // Not a JSON response
            return null;
        }
    }

    private static async Task<T?> ReadModelAsync<T>(HttpResponseMessage response, ParsableFactory<T> factory, CancellationToken cancellationToken)
        where T : IParsable
    {
        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        IParseNode node = await ParseNodeFactory.GetRootParseNodeAsync("application/json", stream, cancellationToken);
        return node.GetObjectValue(factory);
    }

    private static CliException EmptyResponse(HttpResponseMessage response)
        => new($"Umbraco Cloud returned an empty response ({(int)response.StatusCode}).");

    private WithProjectItemRequestBuilder Project(CloudCredentials credentials) => _api.V2.Projects[ParseProjectId(credentials)];

    private Generated.V3.Projects.Item.WithProjectItemRequestBuilder ProjectV3(CloudCredentials credentials) => _api.V3.Projects[ParseProjectId(credentials)];

    /// <summary>
    /// Sends a request that's safe to repeat, retrying transient failures (429, 5xx, network errors and timeouts) with backoff, up to <see cref="MaxPollAttempts" /> attempts.
    /// The request is created for each attempt, as a JSON body can only be sent once. <paramref name="mapError" /> is also told whether the request was repeated,
    /// as an earlier attempt may have succeeded on the server without its response arriving.
    /// </summary>
    private async Task<T> SendIdempotentAsync<T>(
        Func<RequestInformation> createRequest,
        CloudCredentials credentials,
        ParsableFactory<T> factory,
        string action,
        TimeSpan timeout,
        Func<HttpStatusCode, ProblemDetails?, bool, Exception?>? mapError,
        CancellationToken cancellationToken)
        where T : IParsable
    {
        for (int attempt = 1; ; attempt++)
        {
            TimeSpan? retryAfter;
            string failure;
            try
            {
                using HttpRequestMessage request = await CreateRequestAsync(createRequest(), credentials, cancellationToken);
                using CancellationTokenSource timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutSource.CancelAfter(timeout);
                using HttpResponseMessage response = await _httpClient.SendAsync(request, timeoutSource.Token);
                if (IsTransient(response.StatusCode) is false || attempt == MaxPollAttempts)
                {
                    bool retried = attempt > 1;
                    return await ReadAsync(response, factory, cancellationToken, mapError is null ? null : (statusCode, problem) => mapError(statusCode, problem, retried));
                }

                retryAfter = GetRetryAfter(response);
                failure = $"HTTP {(int)response.StatusCode}";
            }
            catch (Exception exception) when (IsTransient(exception, cancellationToken))
            {
                failure = exception is OperationCanceledException ? $"no response within {timeout.TotalSeconds:0} seconds" : exception.Message;
                if (attempt == MaxPollAttempts)
                {
                    throw new CliException($"Umbraco Cloud failed {action} ({failure}).", ExitCodes.Error, innerException: exception);
                }

                retryAfter = null;
            }

            TimeSpan delay = retryAfter is TimeSpan requested ? (requested > MaxRetryAfter ? MaxRetryAfter : requested) : GetBackoff(attempt);
            _reporter.Verbose($"Umbraco Cloud failed {action} ({failure}), retrying in {delay.TotalSeconds:0} seconds (attempt {attempt} of {MaxPollAttempts}).");
            await Task.Delay(delay, _timeProvider, cancellationToken);
        }
    }

    private TimeSpan? GetRetryAfter(HttpResponseMessage response)
    {
        RetryConditionHeaderValue? retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is TimeSpan delta)
        {
            return delta;
        }

        if (retryAfter?.Date is DateTimeOffset date)
        {
            TimeSpan delay = date - _timeProvider.GetUtcNow();
            return delay > TimeSpan.Zero ? delay : TimeSpan.Zero;
        }

        return null;
    }

    /// <summary>
    /// Sends a request that's safe to fail (it changes nothing) within the request timeout, which is an error rather than a cancellation, so it isn't reported as one.
    /// </summary>
    private async Task<HttpResponseMessage> SendWithTimeoutAsync(HttpRequestMessage request, string action, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeout = CreateTimeout(cancellationToken);
        try
        {
            return await _httpClient.SendAsync(request, timeout.Token);
        }
        catch (OperationCanceledException exception) when (cancellationToken.IsCancellationRequested is false)
        {
            throw new CliException($"Umbraco Cloud didn't respond within {RequestTimeout.TotalSeconds:0} seconds to {action}.", ExitCodes.Error, innerException: exception);
        }
    }

    private CancellationTokenSource CreateTimeout(CancellationToken cancellationToken)
    {
        CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        return timeout;
    }

    /// <summary>
    /// Creates the HTTP request for a generated request (a new one for each attempt, as a request can only be sent once), with the API key.
    /// </summary>
    private async Task<HttpRequestMessage> CreateRequestAsync(RequestInformation requestInformation, CloudCredentials credentials, CancellationToken cancellationToken)
    {
        HttpRequestMessage request = await _requestAdapter.ConvertToNativeRequestAsync<HttpRequestMessage>(requestInformation, cancellationToken)
            ?? throw new InvalidOperationException("The request adapter didn't create an HTTP request.");
        request.Headers.Add(ApiKeyHeaderName, credentials.ApiKey);
        return request;
    }

    private async Task<T> ReadAsync<T>(
        HttpResponseMessage response,
        ParsableFactory<T> factory,
        CancellationToken cancellationToken,
        Func<HttpStatusCode, ProblemDetails?, Exception?>? mapError = null)
        where T : IParsable
    {
        await ThrowIfFailedAsync(response, cancellationToken, mapError);
        return await ReadModelAsync(response, factory, cancellationToken) ?? throw EmptyResponse(response);
    }

    /// <param name="response">The response.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="mapError">Gives the exception for a failure the endpoint reports in its own way (the problem is read only once), or <see langword="null" /> for the usual one.</param>
    private async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken cancellationToken, Func<HttpStatusCode, ProblemDetails?, Exception?>? mapError = null)
    {
        _reporter.Verbose($"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.AbsolutePath} responded {(int)response.StatusCode} {response.ReasonPhrase}");

        if (response.IsSuccessStatusCode)
        {
            return;
        }

        ProblemDetails? problem = await TryReadProblemAsync(response, cancellationToken);
        if (mapError?.Invoke(response.StatusCode, problem) is Exception mapped)
        {
            throw mapped;
        }

        throw response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => new CloudApiException(
                response.StatusCode,
                "Umbraco Cloud rejected the credentials (401 Unauthorized).",
                "Check the project ID (--project-id or UMBRACO_CLOUD_PROJECT_ID) and the CI/CD API key (UMBRACO_CLOUD_API_KEY)."),
            _ => new CloudApiException(
                response.StatusCode,
                $"Umbraco Cloud responded {(int)response.StatusCode} {response.ReasonPhrase}{FormatProblem(problem)}."),
        };
    }
}
