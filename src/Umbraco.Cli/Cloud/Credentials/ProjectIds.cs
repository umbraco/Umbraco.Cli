using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud.Credentials;

/// <summary>
/// Validates and normalizes Umbraco Cloud project IDs.
/// </summary>
internal static class ProjectIds
{
    /// <summary>
    /// Returns <paramref name="projectId" /> as a lowercase GUID in the <c>D</c> format.
    /// </summary>
    /// <exception cref="UsageException"><paramref name="projectId" /> isn't a GUID.</exception>
    public static string Normalize(string projectId)
        => Guid.TryParse(projectId?.Trim(), out Guid guid)
            ? guid.ToString("D")
            : throw new UsageException(
                $"'{projectId}' isn't an Umbraco Cloud project ID.",
                "Use the project ID from the Umbraco Cloud Portal (Configuration > CI/CD Flow).");
}
