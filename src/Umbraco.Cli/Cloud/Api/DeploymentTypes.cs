namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// The deployment types of a project (<c>deploymentType</c> of its environments) and of an Artifact (<c>detectedDeploymentType</c>).
/// </summary>
internal static class DeploymentTypes
{
    /// <summary>
    /// Source code, built by Umbraco Cloud from its git repository.
    /// </summary>
    public const string Git = "GitDeployment";

    /// <summary>
    /// Published output (<c>dotnet publish</c>).
    /// </summary>
    public const string Artifact = "ArtifactDeployment";

    public static bool IsGit(string? type) => string.Equals(type, Git, StringComparison.OrdinalIgnoreCase);
}
