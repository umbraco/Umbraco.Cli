using System.Text;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.New;

/// <summary>
/// The text output of <c>umbraco new</c> and <c>umbraco cloud prepare</c>.
/// </summary>
internal static class NewText
{
    /// <summary>
    /// The next step when the Products have none, in the format of <see cref="ProductCatalog.Product.NextSteps" />.
    /// </summary>
    private const string RunLocallyStep = "Run the project locally, so Umbraco installs:\ndotnet run --project \"{projectPath}\"";

    public static string FormatPhase(LifecyclePhase phase) => phase == LifecyclePhase.EndOfLife ? "end-of-life" : phase.ToString().ToLowerInvariant();

    /// <summary>
    /// Formats the result as text: a headline, what was added and written, and the next steps.
    /// </summary>
    /// <param name="result">The result of the command.</param>
    /// <param name="products">The Products installed or already present, whose next steps are listed.</param>
    /// <param name="currentDirectory">The directory the command was run in, which paths in sentences are relative to.</param>
    /// <param name="previousUserSecretsId">The <c>UserSecretsId</c> that was replaced, if any.</param>
    /// <param name="dotUmbracoLeftUnchanged">Whether <c>prepare</c> left an existing <c>.umbraco</c> file unchanged that points at another project (with a warning).</param>
    /// <param name="startInRepositoryRoot">Whether the next steps start by going to the repository root when it isn't the current directory (<c>umbraco new</c> with another
    /// directory), with their paths relative to it: a command that finds the project from the current directory would otherwise search the parent directory.</param>
    public static string Format(
        NewResult result,
        IReadOnlyList<ProductCatalog.Product> products,
        string currentDirectory,
        string? previousUserSecretsId,
        bool dotUmbracoLeftUnchanged = false,
        bool startInRepositoryRoot = false)
    {
        string Relative(string path) => Path.GetRelativePath(currentDirectory, path);
        bool goToRepositoryRoot = startInRepositoryRoot && Relative(result.RepositoryRoot) != ".";
        string StepPath(string path) => Path.GetRelativePath(goToRepositoryRoot ? result.RepositoryRoot : currentDirectory, path);

        var text = new StringBuilder();
        text.AppendLine(FormatHeadline(result, dotUmbracoLeftUnchanged, Relative(result.ProjectPath)));

        foreach (PackageOutcome package in result.Packages)
        {
            string reason = package.Reason == PlannedPackage.IntegrationReason ? "Integration package" : package.Reason;
            text.AppendLine(package.Action switch
            {
                "added" => $"  Added {package.Id} {package.Version} ({reason}).",
                "referenced" => $"  Kept {package.Id} {package.Version} (already referenced).",
                _ => $"  Skipped {package.Id}: no version is compatible with Umbraco {result.CmsVersion}.",
            });
        }

        if (result.FilesWritten.Count > 0)
        {
            text.AppendLine($"  Wrote {result.FilesWritten.Count} {(result.FilesWritten.Count == 1 ? "file" : "files")} (--verbose lists them).");
        }

        if (result.CsprojUpdated is true)
        {
            text.AppendLine($"  Set UserSecretsId in {Relative(result.ProjectPath)}. Commit it, so your team uses the same user secrets.");
        }

        if (result.CredentialsFile is not null)
        {
            text.AppendLine($"  Saved the CI/CD API key to {result.CredentialsFile}.");
        }

        if (result.CopiedValues > 0)
        {
            text.AppendLine($"  Copied {result.CopiedValues} of your own values from the previous user secrets ({previousUserSecretsId}).");
        }

        text.AppendLine(result.Built ? "  Restored and built the project." : "  Restored the project.");
        if (result.Configuration == "pulled")
        {
            string from = result.ConfigurationEnvironment is null ? "Umbraco Cloud" : $"the {result.ConfigurationEnvironment} environment";
            text.AppendLine($"  Pulled the configuration from {from} into the user secrets ({result.UserSecretsId}). The site reads them when it runs in Development.");
        }

        text.AppendLine();
        text.AppendLine("Next steps:");
        int step = 1;
        if (goToRepositoryRoot)
        {
            text.AppendLine($"  {step++}. Go to the new project's directory:");
            text.AppendLine($"       cd \"{Relative(result.RepositoryRoot)}\"");
        }

        if (result.Cloud)
        {
            step = AppendConfigurationStep(text, result, step, StepPath(result.ProjectPath));
        }

        List<string> productSteps = products.SelectMany(product => product.GetNextSteps(result.Cloud)).ToList();
        if (productSteps.Count == 0)
        {
            productSteps.Add(RunLocallyStep);
        }

        foreach (string productStep in productSteps)
        {
            string[] lines = productStep.Replace("{projectPath}", StepPath(result.ProjectPath), StringComparison.Ordinal).Split('\n');
            text.AppendLine($"  {step++}. {lines[0]}");
            foreach (string command in lines.Skip(1))
            {
                text.AppendLine($"       {command}");
            }
        }

        if (result.Cloud)
        {
            AppendDeployStep(text, result, step, StepPath(result.RepositoryRoot), StepPath(result.ProjectPath));
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>
    /// Appends the step that sets up the configuration from Umbraco Cloud, when it is still needed.
    /// </summary>
    /// <returns>The number of the next step.</returns>
    private static int AppendConfigurationStep(StringBuilder text, NewResult result, int step, string projectPath)
    {
        int first = step;
        if (result.Configuration == "not-configured" && result.UserSecretsId is not null)
        {
            // The UserSecretsId is set, only the CI/CD API key was missing. Pull needs a saved key, so connect saves it and pulls
            text.AppendLine($"  {step++}. Save the project's CI/CD API key (Umbraco Cloud Portal: Configuration > CI/CD Flow) for this repository,");
            text.AppendLine("     and pull the configuration from Umbraco Cloud into the user secrets. Run:");
            text.AppendLine($"       umbraco cloud configuration connect --project \"{projectPath}\"");
        }
        else if (result.Configuration != "pulled" && result.UserSecretsId is null)
        {
            // No project ID, or setting the UserSecretsId failed (with a warning)
            text.AppendLine($"  {step++}. Set the project's UserSecretsId, save its CI/CD API key (Umbraco Cloud Portal: Configuration > CI/CD Flow) for this repository,");
            text.AppendLine("     and pull the configuration from Umbraco Cloud into the user secrets. Run:");
            text.AppendLine($"       umbraco cloud configuration connect --project \"{projectPath}\"");
        }
        else if (result.Configuration == "failed")
        {
            // A key from UMBRACO_CLOUD_API_KEY isn't saved, so pull could fail without it: connect saves the key and pulls
            text.AppendLine($"  {step++}. Pull the configuration from Umbraco Cloud into the user secrets, and save the project's CI/CD API key");
            text.AppendLine("     (Umbraco Cloud Portal: Configuration > CI/CD Flow) for this repository. Run:");
            text.AppendLine($"       umbraco cloud configuration connect --project \"{projectPath}\"");
        }

        if (step > first)
        {
            // The Umbraco ID values only come from the configuration: the site starts without them, but its backoffice login doesn't work
            text.AppendLine("     Do this before you run the site locally: without the configuration, the site runs but you can't log in to the backoffice.");
        }

        return step;
    }

    private static void AppendDeployStep(StringBuilder text, NewResult result, int step, string repositoryRoot, string projectPath)
    {
        if (result.DeploymentType == "git")
        {
            text.AppendLine($"  {step}. Upload the source code and deploy it to Umbraco Cloud (a Git deployment, which needs a git work tree):");
            text.AppendLine($"       umbraco cloud artifacts create --path \"{repositoryRoot}\"");
        }
        else
        {
            text.AppendLine($"  {step}. Publish, upload and deploy the site to Umbraco Cloud (an Artifact deployment):");
            text.AppendLine($"       umbraco cloud artifacts create --project \"{projectPath}\"");
        }

        text.AppendLine("       umbraco cloud deployments create --artifact-id <artifact-id> --environment <alias>");
    }

    private static string FormatHeadline(NewResult result, bool dotUmbracoLeftUnchanged, string projectPath)
    {
        string project = $"{projectPath} (Umbraco {result.CmsVersion})";
        if (result.Created)
        {
            return result.Cloud ? $"Created the Umbraco project {project} for Umbraco Cloud." : $"Created the Umbraco project {project}.";
        }

        // "Already prepared" only when nothing was missing: a skipped package or a .umbraco file pointing elsewhere is still missing after this run
        if (dotUmbracoLeftUnchanged || result.Packages.Any(package => package.Action == "unavailable"))
        {
            return $"Partly prepared {project} for Umbraco Cloud: see the warnings.";
        }

        return result.FilesWritten.Count == 0 && result.CsprojUpdated is not true && result.Packages.All(package => package.Action == "referenced")
            ? $"{project} is already prepared for Umbraco Cloud."
            : $"Prepared {project} for Umbraco Cloud.";
    }
}
