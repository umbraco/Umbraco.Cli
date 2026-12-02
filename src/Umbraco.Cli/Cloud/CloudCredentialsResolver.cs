using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Resolves the Umbraco Cloud credentials: the project ID from the option, the environment variable, <c>umbraco-cloud.json</c> (<c>--config</c>, else the uploaded
/// directory), the fixed <c>UserSecretsId</c> of the repository's web project, or the repository's <c>umbraco-cloud.json</c>; and the CI/CD API key from the
/// environment variable or the CLI's credentials file, as secrets are never given as options (see ADR 0009).
/// </summary>
internal static class CloudCredentialsResolver
{
    public const string ProjectIdVariable = "UMBRACO_CLOUD_PROJECT_ID";

    public const string ApiKeyVariable = "UMBRACO_CLOUD_API_KEY";

    /// <summary>
    /// Explains where to find the CI/CD API key and how to set it.
    /// </summary>
    public const string ApiKeyHint = $"Set the {ApiKeyVariable} environment variable to the project's CI/CD API key, from the Umbraco Cloud Portal (Configuration > CI/CD Flow).";

    /// <param name="projectId">The <c>--project-id</c> option.</param>
    /// <param name="environment">The environment, for the environment variables and the current directory.</param>
    /// <param name="config">The <c>umbraco-cloud.json</c> that can give the project ID, or a directory containing it (<c>--config</c>, which must exist).</param>
    /// <param name="uploadDirectory">The uploaded directory (<c>--path</c>), used instead of <paramref name="config" /> when it isn't given.</param>
    public static CloudCredentials Resolve(string? projectId, IEnvironment environment, string? config = null, string? uploadDirectory = null)
    {
        // A missing upload directory is reported when it's uploaded, while a missing --config is an error here
        string? source = config ?? (uploadDirectory is not null && Directory.Exists(Path.GetFullPath(uploadDirectory, environment.CurrentDirectory)) ? uploadDirectory : null);

        string? found = FirstNonEmpty(projectId, environment.GetVariable(ProjectIdVariable))
            ?? (source is null ? null : UmbracoCloudJsonProjectId.Find(Path.GetFullPath(source, environment.CurrentDirectory)))
            ?? (config is null ? FindInRepository(environment.CurrentDirectory) : null);

        string resolvedProjectId = ProjectIds.Normalize(found ?? throw new UsageException(
            "No Umbraco Cloud project ID was specified.",
            source is null
                ? $"Run 'umbraco cloud configuration connect' in the repository of the Umbraco project, use --project-id, or set the {ProjectIdVariable} environment variable."
                : $"Run 'umbraco cloud configuration connect' in the repository of the Umbraco project, use --project-id, set the {ProjectIdVariable} environment variable, or set Deploy:Project:Id in '{source}' (for example with 'umbraco deploy init --project-id')."));

        string resolvedApiKey = FirstNonEmpty(environment.GetVariable(ApiKeyVariable))
            ?? FirstNonEmpty(new CloudCredentialsStore(environment.DataDirectory).Read(resolvedProjectId)?.ApiKey)
            ?? throw new UsageException(
                $"No CI/CD API key is stored for project {resolvedProjectId}, and the {ApiKeyVariable} environment variable isn't set.",
                $"Run 'umbraco cloud configuration connect', or {char.ToLowerInvariant(ApiKeyHint[0])}{ApiKeyHint[1..]}");

        return new CloudCredentials(resolvedProjectId, resolvedApiKey);
    }

    /// <summary>
    /// Finds the project ID of the repository: the fixed <c>UserSecretsId</c> of its web project, else its <c>umbraco-cloud.json</c>.
    /// </summary>
    private static string? FindInRepository(string currentDirectory)
    {
        WebProject? webProject = null;
        try
        {
            webProject = WebProjectLocator.FindCloudProject(currentDirectory);
        }
        catch (UsageException)
        {
            // Several web projects: the repository doesn't point at one, so fall back to umbraco-cloud.json
        }

        return webProject?.ProjectId
            ?? (UmbracoCloudJsonProjectId.Discover(currentDirectory) is string discovered ? UmbracoCloudJsonProjectId.Find(discovered) : null);
    }

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(value => string.IsNullOrWhiteSpace(value) is false)?.Trim();
}
