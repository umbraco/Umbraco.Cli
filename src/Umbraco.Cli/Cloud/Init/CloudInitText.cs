using System.Text;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.New;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.Cloud.Init;

/// <summary>
/// The text output of <c>umbraco cloud init</c> and <c>umbraco cloud prepare</c>.
/// </summary>
internal static class CloudInitText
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
    public static string Format(
        CloudInitResult result,
        IReadOnlyList<ProductCatalog.Product> products,
        string currentDirectory,
        string? previousUserSecretsId,
        bool dotUmbracoLeftUnchanged = false)
    {
        var text = new StringBuilder();
        text.AppendLine(FormatHeadline(result, dotUmbracoLeftUnchanged));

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

        foreach (string file in result.FilesWritten)
        {
            text.AppendLine($"  Wrote {file}");
        }

        if (result.CsprojUpdated)
        {
            text.AppendLine($"  Set UserSecretsId in {Path.GetRelativePath(currentDirectory, result.ProjectPath)}. Commit it, so your team uses the same user secrets.");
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
        if (result.Configuration == "not-configured" && result.UserSecretsId is not null)
        {
            // The UserSecretsId is set, only the CI/CD API key was missing
            text.AppendLine($"  {step++}. Pull the configuration from Umbraco Cloud into the user secrets: set {CloudCredentialsResolver.ApiKeyVariable} to the project's CI/CD API key");
            text.AppendLine("     (Umbraco Cloud Portal: Configuration > CI/CD Flow), and run in the project's directory:");
            text.AppendLine("       umbraco cloud configuration pull");
            text.AppendLine("     Or save the key for this repository and pull with:");
            text.AppendLine("       umbraco cloud configuration init");
        }
        else if (result.Configuration != "pulled" && result.UserSecretsId is null)
        {
            // No project ID, or setting the UserSecretsId failed (with a warning)
            text.AppendLine($"  {step++}. Set the project's UserSecretsId, save its CI/CD API key (Umbraco Cloud Portal: Configuration > CI/CD Flow) for this repository,");
            text.AppendLine("     and pull the configuration from Umbraco Cloud into the user secrets. Run in the project's directory:");
            text.AppendLine("       umbraco cloud configuration init");
        }
        else if (result.Configuration == "failed")
        {
            text.AppendLine($"  {step++}. Pull the configuration from Umbraco Cloud:");
            text.AppendLine("       umbraco cloud configuration pull");
        }

        List<string> productSteps = products.SelectMany(product => product.NextSteps).ToList();
        if (productSteps.Count == 0)
        {
            productSteps.Add(RunLocallyStep);
        }

        foreach (string productStep in productSteps)
        {
            string[] lines = productStep.Replace("{projectPath}", result.ProjectPath, StringComparison.Ordinal).Split('\n');
            text.AppendLine($"  {step++}. {lines[0]}");
            foreach (string command in lines.Skip(1))
            {
                text.AppendLine($"       {command}");
            }
        }

        if (result.DeploymentType == "git")
        {
            text.AppendLine($"  {step}. Deploy the source code to Umbraco Cloud (a Git deployment, which needs a git work tree):");
            text.AppendLine($"       umbraco cloud deployments deploy --path \"{result.RepositoryRoot}\" --environment <alias>");
        }
        else
        {
            text.AppendLine($"  {step}. Deploy the published output to Umbraco Cloud (an Artifact deployment):");
            text.AppendLine($"       dotnet publish \"{result.ProjectPath}\" --configuration Release --output publish");
            text.AppendLine("       umbraco cloud deployments deploy --path publish --environment <alias>");
        }

        return text.ToString().TrimEnd();
    }

    private static string FormatHeadline(CloudInitResult result, bool dotUmbracoLeftUnchanged)
    {
        string project = $"{result.ProjectPath} (Umbraco {result.CmsVersion})";
        if (result.Created)
        {
            return $"Created the Umbraco project {project} for Umbraco Cloud.";
        }

        // "Already prepared" only when nothing was missing: a skipped package or a .umbraco file pointing elsewhere is still missing after this run
        if (dotUmbracoLeftUnchanged || result.Packages.Any(package => package.Action == "unavailable"))
        {
            return $"Partly prepared {project} for Umbraco Cloud: see the warnings.";
        }

        return result.FilesWritten.Count == 0 && result.CsprojUpdated is false && result.Packages.All(package => package.Action == "referenced")
            ? $"{project} is already prepared for Umbraco Cloud."
            : $"Prepared {project} for Umbraco Cloud.";
    }
}
