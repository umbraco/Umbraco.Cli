namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// The CI systems <c>umbraco cloud pipelines create</c> writes a pipeline for.
/// </summary>
internal enum PipelineProvider
{
    GitHub,
    AzureDevOps,
}

/// <summary>
/// The <c>--provider</c> values of the <see cref="PipelineProvider" />s, and the names the prompt shows.
/// </summary>
internal static class PipelineProviders
{
    public const string GitHubValue = "github";

    public const string AzureDevOpsValue = "azure-devops";

    public static PipelineProvider Parse(string optionValue) => optionValue switch
    {
        GitHubValue => PipelineProvider.GitHub,
        AzureDevOpsValue => PipelineProvider.AzureDevOps,
        _ => throw new ArgumentOutOfRangeException(nameof(optionValue), optionValue, "Not a --provider value."),
    };

    public static string ToOptionValue(PipelineProvider provider) => provider switch
    {
        PipelineProvider.GitHub => GitHubValue,
        PipelineProvider.AzureDevOps => AzureDevOpsValue,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    public static string Label(PipelineProvider provider) => provider switch
    {
        PipelineProvider.GitHub => "GitHub Actions",
        PipelineProvider.AzureDevOps => "Azure Pipelines",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };
}
