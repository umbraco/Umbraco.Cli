using System.Globalization;
using System.Text;

namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// The Azure Pipelines file: a Build stage that publishes and uploads the site, then a stage per Environment with a deployment job, each depending on the one before.
/// </summary>
internal sealed class AzurePipelinesFile : IPipelineFile
{
    private const int BuildStepIndent = 10;

    private const int DeploymentStepIndent = 16;

    public string RelativePath => "azure-pipelines.yml";

    public string Write(PipelineFileInput input)
    {
        var stages = new StringBuilder();
        string? previous = null;
        foreach (PipelineTarget target in input.Plan.Targets)
        {
            // stageDependencies only reaches the stages in dependsOn, so every deploy stage depends on Build for the artifact ID
            stages.Append(PipelineTemplate.Render(target.RollingUpdate ? "azure-devops/rolling-update-stage.yml.template" : "azure-devops/deploy-stage.yml.template", new Dictionary<string, string>
            {
                ["jobId"] = target.JobId,
                ["alias"] = PipelineYaml.Escape(target.Alias),
                ["dependsOn"] = previous is null ? "Build" : $"Build, {previous}",
                ["useDotnet"] = UseDotnet(input.Dotnet with { UseGlobalJson = false }, DeploymentStepIndent),
            }));
            previous = target.JobId;
        }

        return PipelineTemplate.Render("azure-devops/pipeline.yml.template", new Dictionary<string, string>
        {
            ["cliVersion"] = PipelineYaml.Escape(input.CliVersion),
            ["date"] = input.WrittenOn.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
            ["notDeployed"] = PipelineYaml.NotDeployedComment(input.Plan),
            ["projectId"] = PipelineYaml.Escape(input.Plan.ProjectId),
            ["useDotnet"] = UseDotnet(input.Dotnet, BuildStepIndent),
            ["projectPath"] = PipelineYaml.Escape(input.ProjectPath),
            ["deployStages"] = stages.ToString(),
        });
    }

    public IReadOnlyList<string> SetupSteps(PipelinePlan plan) =>
    [
        "Create a pipeline in Azure DevOps from azure-pipelines.yml.",
        "Add the secret variable UMBRACO_CLOUD_API_KEY to the pipeline: the CI/CD API key from the Cloud Portal.",
        $"Add an approval to the Azure DevOps environment \"{plan.Targets[^1].Alias}\" to approve deployments to it.",
        "Add an exclusive lock check to each environment, so one deployment runs at a time.",
    ];

    /// <summary>
    /// The <c>UseDotNet@2</c> steps at <paramref name="indent" />: the SDK <c>global.json</c> pins, when there is one, and the version the Umbraco CLI runs on.
    /// </summary>
    private static string UseDotnet(DotnetSdk sdk, int indent)
    {
        string pad = new(' ', indent);
        var steps = new StringBuilder();
        if (sdk.UseGlobalJson)
        {
            steps.Append(pad).Append("- task: UseDotNet@2\n")
                .Append(pad).Append("  displayName: Install the .NET SDK from global.json\n")
                .Append(pad).Append("  inputs:\n")
                .Append(pad).Append("    packageType: sdk\n")
                .Append(pad).Append("    useGlobalJson: true\n\n");
        }

        steps.Append(pad).Append("- task: UseDotNet@2\n")
            .Append(pad).Append(sdk.UseGlobalJson ? "  displayName: Install the .NET SDK the Umbraco CLI runs on\n" : "  displayName: Install the .NET SDK\n")
            .Append(pad).Append("  inputs:\n")
            .Append(pad).Append("    packageType: sdk\n")
            .Append(pad).Append("    version: ").Append(PipelineYaml.Quote(sdk.Version));
        return steps.ToString();
    }
}
