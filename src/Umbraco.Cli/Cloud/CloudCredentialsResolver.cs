using System.Xml;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Resolves the Umbraco Cloud credentials. The project ID is never guessed: it's the option, the environment variable, or the project connected with
/// <c>umbraco cloud configuration connect</c> (its fixed <c>UserSecretsId</c>, with the CLI's credentials file for that project present), either the one the command
/// applies to (<c>--project</c>) or the one found from a directory: the uploaded one (<c>--path</c>), else the current directory. The CI/CD API key is the environment
/// variable or the CLI's credentials file, as secrets are never given as options (see ADR 0009).
/// </summary>
internal static class CloudCredentialsResolver
{
    public const string ProjectIdVariable = "UMBRACO_CLOUD_PROJECT_ID";

    public const string ApiKeyVariable = "UMBRACO_CLOUD_API_KEY";

    /// <summary>
    /// Explains where to find the CI/CD API key and how to set it.
    /// </summary>
    public const string ApiKeyHint = $"Set the {ApiKeyVariable} environment variable to the project's CI/CD API key, from the Umbraco Cloud Portal (Configuration > CI/CD Flow).";

    /// <summary>
    /// Explains how to connect a project, or to give the project ID without one.
    /// </summary>
    public const string ConnectHint = "Run 'umbraco cloud configuration connect' in the directory of the Umbraco project, or use --project-id (or set UMBRACO_CLOUD_PROJECT_ID and UMBRACO_CLOUD_API_KEY in a pipeline).";

    /// <param name="projectId">The <c>--project-id</c> option.</param>
    /// <param name="environment">The environment, for the environment variables, the credentials store and the current directory.</param>
    /// <param name="projectFile">The full path of the project file the command applies to (<c>--project</c>), used instead of finding the project from the current directory.</param>
    /// <param name="searchDirectory">The full path of the directory to find the connected project from when there's no <paramref name="projectFile" /> (the directory <c>--path</c> uploads), instead of the current directory.</param>
    /// <exception cref="UsageException">There's no project ID, no connected project, or no API key.</exception>
    public static CloudCredentials Resolve(string? projectId, IEnvironment environment, string? projectFile = null, string? searchDirectory = null)
    {
        var store = new CloudCredentialsStore(environment.DataDirectory);
        string resolvedProjectId = ProjectIds.Normalize(FirstNonEmpty(projectId, environment.GetVariable(ProjectIdVariable)) ?? FindConnected(environment, store, projectFile, searchDirectory));

        string resolvedApiKey = FirstNonEmpty(environment.GetVariable(ApiKeyVariable))
            ?? FirstNonEmpty(store.Read(resolvedProjectId)?.ApiKey)
            ?? throw new UsageException(
                $"No CI/CD API key is stored for project {resolvedProjectId}, and the {ApiKeyVariable} environment variable isn't set.",
                $"Run 'umbraco cloud configuration connect', or {char.ToLowerInvariant(ApiKeyHint[0])}{ApiKeyHint[1..]}");

        return new CloudCredentials(resolvedProjectId, resolvedApiKey);
    }

    /// <summary>
    /// Finds the ID of the connected project: the fixed <c>UserSecretsId</c> of the project file, with the CLI's credentials file for that project.
    /// </summary>
    private static string FindConnected(IEnvironment environment, CloudCredentialsStore store, string? projectFile, string? searchDirectory)
    {
        string? csproj;
        string? id;
        if (projectFile is not null)
        {
            csproj = projectFile;
            id = ReadProjectId(projectFile);
        }
        else
        {
            string directory = searchDirectory ?? environment.CurrentDirectory;
            WebProject? webProject = WebProjectLocator.FindCloudProject(directory);
            csproj = webProject?.CsprojPath ?? WebProjectLocator.FindProject(directory);
            id = webProject?.ProjectId;
        }

        if (csproj is null)
        {
            throw new UsageException("No connected Umbraco Cloud project was found.", ConnectHint);
        }

        return id is not null && store.Read(id) is not null
            ? id
            : throw new UsageException($"{Path.GetRelativePath(environment.CurrentDirectory, csproj)} isn't connected to Umbraco Cloud on this machine.", ConnectHint);
    }

    private static string? ReadProjectId(string csprojPath)
    {
        try
        {
            return CsprojUserSecretsId.ProjectIdOf(CsprojUserSecretsId.Read(csprojPath));
        }
        catch (Exception exception) when (exception is CliException or XmlException or IOException or UnauthorizedAccessException)
        {
            // A project file that can't be read isn't connected
            return null;
        }
    }

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(value => string.IsNullOrWhiteSpace(value) is false)?.Trim();
}
