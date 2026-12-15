namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// The pipeline file of one CI system.
/// </summary>
internal interface IPipelineFile
{
    /// <summary>
    /// Where the file goes, relative to the repository root, with <c>/</c> separators.
    /// </summary>
    string RelativePath { get; }

    /// <summary>
    /// The file's content, with <c>\n</c> line endings.
    /// </summary>
    string Write(PipelineFileInput input);

    /// <summary>
    /// What to set up in the CI system before the pipeline's first run, one sentence each.
    /// </summary>
    IReadOnlyList<string> SetupSteps(PipelinePlan plan);
}

/// <summary>
/// The <see cref="IPipelineFile" /> of each <see cref="PipelineProvider" />.
/// </summary>
internal static class PipelineFiles
{
    public static IPipelineFile For(PipelineProvider provider) => provider switch
    {
        PipelineProvider.GitHub => new GitHubActionsWorkflow(),
        PipelineProvider.AzureDevOps => throw new NotImplementedException(),
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };
}

/// <summary>
/// The major versions of the GitHub Actions a generated workflow uses: bump them here.
/// </summary>
internal static class PipelineVersions
{
    public const string Checkout = "v6";

    public const string SetupDotnet = "v5";
}
