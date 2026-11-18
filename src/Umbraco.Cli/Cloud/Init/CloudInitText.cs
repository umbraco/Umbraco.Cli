using System.Text;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Releases;

namespace Umbraco.Cli.Cloud.Init;

/// <summary>
/// The text output of <c>umbraco cloud init</c> and <c>umbraco cloud prepare</c>.
/// </summary>
internal static class CloudInitText
{
    public static string FormatPhase(LifecyclePhase phase) => phase == LifecyclePhase.EndOfLife ? "end-of-life" : phase.ToString().ToLowerInvariant();

    public static string Format(CloudInitResult result)
    {
        var text = new StringBuilder();
        bool alreadyPrepared = result.Created is false && result.FilesWritten.Count == 0 && result.Packages.All(package => package.Action != "added");
        text.AppendLine(result.Created
            ? $"Created the Umbraco project {result.ProjectPath} (Umbraco {result.CmsVersion}) for Umbraco Cloud."
            : alreadyPrepared
                ? $"{result.ProjectPath} (Umbraco {result.CmsVersion}) is already prepared for Umbraco Cloud."
                : $"Prepared {result.ProjectPath} (Umbraco {result.CmsVersion}) for Umbraco Cloud.");

        foreach (CloudInitPackage package in result.Packages)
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

        if (result.Identity == "placeholder")
        {
            text.AppendLine("  umbraco-cloud.json has placeholder Umbraco ID values: the backoffice login works locally, but Umbraco ID login doesn't (Umbraco Cloud environments use their own values). The CLI never writes the real values, because the client secret is a secret.");
        }

        text.AppendLine(result.Built ? "  Restored and built the project." : "  Restored the project.");
        if (result.Secrets == "pulled")
        {
            text.AppendLine($"  Pulled the local development values from Umbraco Cloud into {LocalEnvironmentFile.FileName}.");
        }

        text.AppendLine();
        text.AppendLine("Next steps:");
        int step = 1;
        if (result.Secrets == "not-configured")
        {
            text.AppendLine($"  {step++}. Save the project's ID and CI/CD API key (Umbraco Cloud Portal: Configuration > CI/CD Flow) for this repository,");
            text.AppendLine("     and pull the local development values from Umbraco Cloud:");
            text.AppendLine("       umbraco cloud secrets init");
        }
        else if (result.Secrets == "failed")
        {
            text.AppendLine($"  {step++}. Pull the local development values from Umbraco Cloud:");
            text.AppendLine("       umbraco cloud secrets pull");
        }

        text.AppendLine($"  {step++}. Optionally configure the environments to transfer content between with Umbraco Deploy (Umbraco Cloud provisions the ApiSecret):");
        text.AppendLine($"       umbraco deploy init --project \"{result.ProjectPath}\"");
        text.AppendLine($"  {step++}. Run the project locally first, so Umbraco installs and Umbraco Deploy writes the schema to umbraco/Deploy/Revision:");
        text.AppendLine($"       dotnet run --project \"{result.ProjectPath}\"");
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
}
