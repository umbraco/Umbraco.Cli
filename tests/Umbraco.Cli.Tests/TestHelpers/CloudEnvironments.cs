namespace Umbraco.Cli.Tests.TestHelpers;

/// <summary>
/// Responses of <c>GET /v2/projects/{projectId}/environments</c> for the commands that look the Environments up after a failure.
/// </summary>
internal static class CloudEnvironments
{
    /// <summary>
    /// A project with <c>dev</c> (which a deployment can target) promoting to <c>live</c> (which it can't).
    /// </summary>
    public const string DevAndLive = """
        {
          "projectId": "00000000-0000-0000-0000-000000000001",
          "deploymentType": "ArtifactDeployment",
          "environments": [
            { "id": "e0000000-0000-0000-0000-000000000001", "alias": "dev", "displayName": "Development", "type": "Mainline", "nextEnvironmentId": "e0000000-0000-0000-0000-000000000002", "canTarget": true },
            { "id": "e0000000-0000-0000-0000-000000000002", "alias": "live", "displayName": "Live", "type": "Mainline", "nextEnvironmentId": null, "canTarget": false }
          ]
        }
        """;

    /// <summary>
    /// A response that can't be read, so the lookup fails without the retries (and their delays) that a 5xx or a connection failure gets.
    /// </summary>
    public const string Malformed = """{ "environments": [""";
}
