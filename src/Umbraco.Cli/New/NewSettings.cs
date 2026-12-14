namespace Umbraco.Cli.New;

/// <summary>
/// The options of <c>umbraco new</c>.
/// </summary>
internal sealed record NewSettings
{
    /// <summary>
    /// Gets whether the Umbraco project is for Umbraco Cloud (<c>--cloud</c>), or <c>null</c> when not given.
    /// </summary>
    public bool? Cloud { get; init; }

    /// <summary>
    /// Gets <c>artifact</c> (published output) or <c>git</c> (source code): how the Umbraco project is deployed to Umbraco Cloud, or <c>null</c> when not given
    /// (Umbraco Cloud projects then use <c>artifact</c>).
    /// </summary>
    public string? DeploymentType { get; init; }

    public bool IsGitDeployment => DeploymentType == "git";

    /// <summary>
    /// Gets the Umbraco Cloud project ID (<c>--project-id</c>), as given, or <c>null</c> when not given. It implies Umbraco Cloud.
    /// </summary>
    public string? ProjectId { get; init; }

    public string? Name { get; init; }

    /// <summary>
    /// Gets the directory to create the Umbraco project in (<c>--directory</c>), as given, or <c>null</c> when not given (it's then asked for in an
    /// interactive terminal, and otherwise the current directory).
    /// </summary>
    public string? Directory { get; init; }

    public string? Version { get; init; }

    /// <summary>
    /// Gets <c>ide</c> or <c>backoffice</c> (the <c>umbraco</c> template's development mode), or <c>null</c> for the default (<c>ide</c>).
    /// </summary>
    public string? DevelopmentMode { get; init; }

    /// <summary>
    /// Gets a value indicating whether to create no <c>.gitignore</c> files (also passed to the <c>umbraco</c> template).
    /// </summary>
    public bool ExcludeGitignore { get; init; }

    public IReadOnlyList<string> Add { get; init; } = [];

    public bool AllowEndOfLife { get; init; }

    public bool NoBuild { get; init; }

    public bool NonInteractive { get; init; }

    public IReadOnlyList<string> TemplateOptions { get; init; } = [];
}
