using System.Xml;
using Umbraco.Cli.Cloud.Init;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud.Projects;

/// <summary>
/// A web project whose <c>UserSecretsId</c> is a fixed Umbraco Cloud one.
/// </summary>
/// <param name="CsprojPath">The full path of the project file.</param>
/// <param name="UserSecretsId">The <c>UserSecretsId</c> as written in the project file.</param>
/// <param name="ProjectId">The normalized Cloud project ID.</param>
internal sealed record WebProject(string CsprojPath, string UserSecretsId, string ProjectId);

/// <summary>
/// Finds the web project a command run in a directory applies to.
/// </summary>
internal static class WebProjectLocator
{
    /// <summary>
    /// Finds the project file for a command run in <paramref name="currentDirectory" />: the one the nearest <c>.umbraco</c> file points at (searching up to the root of the
    /// git repository), else the only <c>*.csproj</c> in the current directory. Outside a repository, only the current directory is checked. Returns <c>null</c> when there's none.
    /// </summary>
    public static string? FindProject(string currentDirectory)
    {
        string start = Path.GetFullPath(currentDirectory);
        string? root = RepositoryRoot.Find(start);

        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        {
            string dotUmbraco = Path.Combine(directory.FullName, DotUmbracoFile.FileName);
            if (File.Exists(dotUmbraco) && DotUmbracoFile.Resolve(dotUmbraco) is string csproj && File.Exists(csproj))
            {
                return csproj;
            }

            if (root is null || SamePath(directory.FullName, root))
            {
                break;
            }
        }

        string[] csprojs = Directory.GetFiles(start, "*.csproj");
        return csprojs.Length == 1 ? csprojs[0] : null;
    }

    /// <summary>
    /// Finds the web project with a fixed Cloud <c>UserSecretsId</c>: <see cref="FindProject" />'s when it has one, else the one below the repository root (up to four levels deep;
    /// <c>bin</c>, <c>obj</c>, <c>node_modules</c> and folders starting with a dot are skipped). Several project files of the same Cloud project give the one nearest to
    /// <paramref name="currentDirectory" />. Returns <c>null</c> when there's none, and outside a repository doesn't search below.
    /// </summary>
    /// <exception cref="UsageException">Project files of several Cloud projects were found below the repository root.</exception>
    public static WebProject? FindCloudProject(string currentDirectory)
    {
        string start = Path.GetFullPath(currentDirectory);
        if (FindProject(start) is string found && Cloud(found) is { } own)
        {
            return own;
        }

        if (RepositoryRoot.Find(start) is not string root)
        {
            return null;
        }

        List<WebProject> projects = ProjectDirectories.Enumerate(root)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.csproj"))
            .Select(Cloud)
            .OfType<WebProject>()
            .ToList();

        if (projects.Select(project => project.ProjectId).Distinct().Count() > 1)
        {
            throw new UsageException(
                $"Several Umbraco Cloud projects were found: {string.Join(", ", projects.Select(project => Path.GetRelativePath(start, project.CsprojPath)).Order(StringComparer.Ordinal))}.",
                "Run the command in the directory of the Umbraco project.");
        }

        return projects
            .OrderBy(project => Segments(Path.GetRelativePath(start, Path.GetDirectoryName(project.CsprojPath)!)))
            .ThenBy(project => project.CsprojPath, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static WebProject? Cloud(string csprojPath)
    {
        string? id;
        try
        {
            id = CsprojUserSecretsId.Read(csprojPath);
        }
        catch (XmlException)
        {
            // A project file that isn't valid XML can't be the web project
            return null;
        }

        return CsprojUserSecretsId.ProjectIdOf(id) is { } projectId ? new WebProject(Path.GetFullPath(csprojPath), id!, projectId) : null;
    }

    private static int Segments(string relativePath)
        => relativePath == "." ? 0 : relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length;

    private static bool SamePath(string a, string b)
        => string.Equals(a.TrimEnd(Path.DirectorySeparatorChar), b.TrimEnd(Path.DirectorySeparatorChar), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
