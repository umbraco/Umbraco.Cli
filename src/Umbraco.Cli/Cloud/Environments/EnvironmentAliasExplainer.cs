using System.Net;
using System.Text.Json;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Environments;

/// <summary>
/// Explains a failure caused by a wrong <c>--environment</c> alias by naming the aliases the project has.
/// It's only used once a command has already failed (or found nothing), so a command that works never makes the extra request.
/// </summary>
internal sealed class EnvironmentAliasExplainer
{
    private readonly ICloudApiClient _cloudApiClient;
    private readonly IReporter _reporter;

    public EnvironmentAliasExplainer(ICloudApiClient cloudApiClient, IReporter reporter)
    {
        _cloudApiClient = cloudApiClient;
        _reporter = reporter;
    }

    /// <summary>
    /// Gets a value indicating whether an API error with this status code may be caused by the alias: a client error that isn't about the credentials
    /// or a conflict. Starting a Deployment answers 409 about an Environment that exists; swap and reject, which also answer 409 when nothing awaits a swap,
    /// check a conflict themselves.
    /// </summary>
    public static bool MayBeTheAlias(HttpStatusCode statusCode)
        => (int)statusCode is >= 400 and < 500 && statusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Conflict);

    /// <summary>
    /// Gets the error to report instead when the project has no Environment with <paramref name="environmentAlias" /> (or, when <paramref name="deploying" />,
    /// one a Deployment can't target), with <paramref name="extraHint" /> appended to its hint; <see langword="null" /> when the alias isn't the problem
    /// or the Environments couldn't be looked up, so the original error stands.
    /// </summary>
    public async Task<UsageException?> ExplainAsync(CloudCredentials credentials, string environmentAlias, bool deploying, CancellationToken cancellationToken, string? extraHint = null)
    {
        IReadOnlyList<ProjectEnvironment> environments;
        try
        {
            environments = EnvironmentOrder.Sort((await _cloudApiClient.ListEnvironmentsAsync(credentials, cancellationToken)).Environments);
        }
        catch (Exception exception) when (exception is CliException or HttpRequestException or JsonException
            || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested is false))
        {
            _reporter.Verbose($"Couldn't get the environments to check '{environmentAlias}': {exception.Message}");
            return null;
        }

        ProjectEnvironment? environment = environments.FirstOrDefault(environment => string.Equals(environment.Alias, environmentAlias, StringComparison.OrdinalIgnoreCase));
        if (environment is null)
        {
            return new UsageException(
                $"Umbraco Cloud project {credentials.ProjectId} has no environment '{environmentAlias}'.",
                Hint(environments.Count == 0 ? "The project has no environments." : $"The available aliases are: {EnvironmentOrder.JoinAliases(environments)}.", extraHint));
        }

        if (deploying && environment.CanTarget is false)
        {
            ProjectEnvironment[] targets = [.. environments.Where(environment => environment.CanTarget)];
            return new UsageException(
                $"Environment '{TextTable.Cell(environment.Alias)}' of Umbraco Cloud project {credentials.ProjectId} can't be deployed to.",
                Hint(targets.Length == 0 ? "No environment of this project can be deployed to." : $"Deploy to one of: {EnvironmentOrder.JoinAliases(targets)}.", extraHint));
        }

        return null;
    }

    private static string Hint(string hint, string? extraHint) => extraHint is null ? hint : $"{hint} {extraHint}";
}
