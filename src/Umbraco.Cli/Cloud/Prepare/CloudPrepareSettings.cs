namespace Umbraco.Cli.Cloud.Prepare;

/// <summary>
/// The options of <c>umbraco cloud prepare</c>.
/// </summary>
internal sealed record CloudPrepareSettings
{
    public string? Project { get; init; }

    /// <summary>
    /// Gets <c>artifact</c> (published output, the default) or <c>git</c> (source code): how the Umbraco project is deployed to Umbraco Cloud.
    /// </summary>
    public string DeploymentType { get; init; } = "artifact";

    public bool IsGitDeployment => DeploymentType == "git";

    public IReadOnlyList<string> Add { get; init; } = [];

    public bool NoBuild { get; init; }

    public bool NonInteractive { get; init; }
}
