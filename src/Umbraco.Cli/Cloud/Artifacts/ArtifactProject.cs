using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Deploy.ProjectDetection;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// Resolves the <c>--project</c> of <c>umbraco cloud artifacts create</c>.
/// </summary>
internal static class ArtifactProject
{
    /// <summary>
    /// Gets the full path of the project file to publish: <paramref name="project" /> itself, or the only project file in that directory.
    /// </summary>
    /// <param name="project">The <c>--project</c> option: a project file or a directory.</param>
    /// <param name="currentDirectory">The current directory, which a relative <paramref name="project" /> is relative to.</param>
    /// <exception cref="UsageException">There is no single project file, or the project has a <c>.umbraco</c> file (it's a Git deployment, which Umbraco Cloud builds from source code).</exception>
    public static string Resolve(string project, string currentDirectory)
    {
        string csproj = ProjectLocator.Locate(project, currentDirectory, noProjectHint: "Point --project at the site's .csproj or a directory containing exactly one.");

        if (WebProjectLocator.FindDotUmbraco(Path.GetDirectoryName(csproj)!) is string dotUmbraco)
        {
            throw new UsageException(
                $"{Path.GetRelativePath(currentDirectory, csproj)} deploys its source code (it has a .umbraco file), so Umbraco Cloud builds it.",
                $"Upload the source code with --path \"{Path.GetRelativePath(currentDirectory, Path.GetDirectoryName(dotUmbraco)!)}\" instead.");
        }

        return csproj;
    }
}
