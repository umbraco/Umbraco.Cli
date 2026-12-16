using System.Globalization;
using System.Text;

namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// The GitHub Actions workflow: a build job that publishes and uploads the site, then a deploy job per Environment, each needing the one before.
/// </summary>
internal sealed class GitHubActionsWorkflow : IPipelineFile
{
    public string RelativePath => ".github/workflows/umbraco-cloud.yml";

    public string Write(PipelineFileInput input)
    {
        var jobs = new StringBuilder();
        string? previous = null;
        foreach (PipelineTarget target in input.Plan.Targets)
        {
            jobs.Append(PipelineTemplate.Render(target.RollingUpdate ? "github/rolling-update-job.yml.template" : "github/deploy-job.yml.template", new Dictionary<string, string>
            {
                ["jobId"] = target.JobId,
                ["alias"] = PipelineYaml.Escape(target.Alias),
                ["needs"] = previous is null ? "build" : $"build, {previous}",
                ["setupDotnetVersion"] = PipelineVersions.SetupDotnet,
                ["dotnetVersion"] = PipelineYaml.Escape(input.Dotnet.Version),
            }));
            previous = target.JobId;
        }

        return PipelineTemplate.Render("github/workflow.yml.template", new Dictionary<string, string>
        {
            ["cliVersion"] = PipelineYaml.Escape(input.CliVersion),
            ["date"] = input.WrittenOn.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
            ["notDeployed"] = PipelineYaml.NotDeployedComment(input.Plan),
            ["branch"] = PipelineYaml.Escape(input.Branch),
            ["projectId"] = PipelineYaml.Escape(input.Plan.ProjectId),
            ["checkoutVersion"] = PipelineVersions.Checkout,
            ["setupDotnetVersion"] = PipelineVersions.SetupDotnet,
            ["dotnetWith"] = DotnetWith(input.Dotnet),
            ["projectPath"] = PipelineYaml.Escape(input.ProjectPath),
            ["deployJobs"] = jobs.ToString(),
        });
    }

    public IReadOnlyList<string> SetupSteps(PipelinePlan plan) =>
    [
        "Add the repository secret UMBRACO_CLOUD_API_KEY: the CI/CD API key from the Cloud Portal.",
        $"Add required reviewers to the GitHub environment \"{plan.Targets[^1].Alias}\" to approve deployments to it.",
    ];

    /// <summary>
    /// The <c>with:</c> of <c>actions/setup-dotnet</c> in the build job. With a <c>global.json</c> it installs that SDK as well, as the Umbraco CLI needs .NET 10 or later.
    /// </summary>
    private static string DotnetWith(DotnetSdk sdk)
    {
        const string indent = "          ";
        string version = $"dotnet-version: {PipelineYaml.Quote(sdk.Version)}";
        return sdk.UseGlobalJson
            ? $"{indent}global-json-file: global.json\n{indent}{version} # the Umbraco CLI runs on .NET 10 or later"
            : indent + version;
    }
}
