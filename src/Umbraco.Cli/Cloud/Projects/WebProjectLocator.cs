using System.Xml;
using Umbraco.Cli.Cloud.Readiness;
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
/// Finds the web project a command run in a directory applies to. A project file is only used when it's inside the git repository (or the current directory outside
/// one), with symbolic links followed, so a cloned repository can't point the CLI at a file elsewhere.
/// </summary>
internal static class WebProjectLocator
{
    /// <summary>
    /// How many symbolic links are followed in one path before it counts as outside (like <c>SYMLOOP_MAX</c>).
    /// </summary>
    private const int MaxLinks = 40;

    /// <summary>
    /// Finds the project file for a command run in <paramref name="currentDirectory" />: the one the nearest <c>.umbraco</c> file points at (searching up to the root of the
    /// git repository), else the only <c>*.csproj</c> in the current directory. Outside a repository, only the current directory is checked. Returns <c>null</c> when there's none.
    /// </summary>
    /// <exception cref="UsageException">The project file is outside the repository (or the current directory outside one), with symbolic links followed.</exception>
    public static string? FindProject(string currentDirectory)
    {
        string start = Path.GetFullPath(currentDirectory);
        string? root = RepositoryRoot.Find(start);
        string boundary = root ?? start;

        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        {
            string dotUmbraco = Path.Combine(directory.FullName, DotUmbracoFile.FileName);
            if (File.Exists(dotUmbraco) && DotUmbracoFile.Resolve(dotUmbraco) is string csproj && File.Exists(csproj))
            {
                return Inside(csproj, boundary, $"{dotUmbraco} points at {csproj}");
            }

            if (root is null || SamePath(directory.FullName, root))
            {
                break;
            }
        }

        string[] csprojs = Directory.GetFiles(start, "*.csproj");
        return csprojs.Length == 1 ? Inside(csprojs[0], boundary, $"The project file {csprojs[0]} is a symbolic link to a file") : null;
    }

    /// <summary>
    /// Finds the nearest <c>.umbraco</c> file from <paramref name="directory" /> up to the root of the git repository. Outside a repository, only <paramref name="directory" /> is checked.
    /// Returns its full path, or <c>null</c> when there's none.
    /// </summary>
    public static string? FindDotUmbraco(string directory)
    {
        string start = Path.GetFullPath(directory);
        string? root = RepositoryRoot.Find(start);

        for (DirectoryInfo? current = new(start); current is not null; current = current.Parent)
        {
            string dotUmbraco = Path.Combine(current.FullName, DotUmbracoFile.FileName);
            if (File.Exists(dotUmbraco))
            {
                return dotUmbraco;
            }

            if (root is null || SamePath(current.FullName, root))
            {
                break;
            }
        }

        return null;
    }

    /// <summary>
    /// Finds the web project with a fixed Cloud <c>UserSecretsId</c>: <see cref="FindProject" />'s when it has one, else the one below the repository root, or below the current
    /// directory outside a repository (up to four levels deep; <c>bin</c>, <c>obj</c>, <c>node_modules</c> and folders starting with a dot are skipped, as are symbolic links to
    /// files outside it, and project files that can't be read). Several project files of the same Cloud project give the one nearest to <paramref name="currentDirectory" />.
    /// Returns <c>null</c> when there's none.
    /// </summary>
    /// <exception cref="UsageException">Project files of several Cloud projects were found below the root, or <see cref="FindProject" />'s is outside it.</exception>
    public static WebProject? FindCloudProject(string currentDirectory)
    {
        string start = Path.GetFullPath(currentDirectory);
        if (FindProject(start) is string found && Cloud(found) is { } own)
        {
            return own;
        }

        List<WebProject> projects = ProjectFilesBelow(SearchRoot(start))
            .Select(Cloud)
            .OfType<WebProject>()
            .ToList();

        if (projects.Select(project => project.ProjectId).Distinct().Count() > 1)
        {
            throw new UsageException(
                $"Several Umbraco Cloud projects were found: {Describe(projects.Select(project => project.CsprojPath), start)}.",
                "Run the command in the directory of the Umbraco project.");
        }

        return projects
            .OrderBy(project => Segments(Path.GetRelativePath(start, Path.GetDirectoryName(project.CsprojPath)!)))
            .ThenBy(project => project.CsprojPath, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    /// <summary>
    /// Finds the project file to set the fixed <c>UserSecretsId</c> on: <see cref="FindProject" />'s, else the one with a fixed Cloud <c>UserSecretsId</c> below the
    /// repository root, or the current directory outside a repository (<see cref="FindCloudProject" />), else the only project file below it whatever its <c>UserSecretsId</c>.
    /// Returns <c>null</c> when there's none.
    /// </summary>
    /// <exception cref="UsageException">Several projects were found below the root, or <see cref="FindProject" />'s is outside it.</exception>
    public static string? FindProjectToSetUp(string currentDirectory)
    {
        string start = Path.GetFullPath(currentDirectory);
        if ((FindProject(start) ?? FindCloudProject(start)?.CsprojPath) is string found)
        {
            return found;
        }

        List<string> projects = ProjectFilesBelow(SearchRoot(start)).ToList();
        return projects.Count > 1
            ? throw new UsageException($"Several Umbraco projects were found: {Describe(projects, start)}.", "Run the command in the directory of the Umbraco project.")
            : projects.SingleOrDefault();
    }

    /// <summary>
    /// Gets whether <paramref name="path" /> is below <paramref name="boundary" /> once every symbolic link in either path is followed.
    /// A path that can't be resolved (a link loop, or a link that can't be read) counts as outside.
    /// </summary>
    internal static bool IsInside(string path, string boundary)
    {
        string relative;
        try
        {
            int links = 0;
            relative = Path.GetRelativePath(RealPath(boundary, ref links), RealPath(path, ref links));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return relative != "."
            && relative != ".."
            && Path.IsPathRooted(relative) is false
            && relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) is false;
    }

    /// <summary>
    /// Gets the root of the search below: the git repository root, else the current directory (for example right after <c>umbraco new</c>, which doesn't create a repository).
    /// </summary>
    private static string SearchRoot(string start) => RepositoryRoot.Find(start) ?? start;

    /// <summary>
    /// Gets the project files below <paramref name="root" /> (see <see cref="ProjectDirectories" />), leaving out symbolic links to files outside it and folders that can't be read.
    /// </summary>
    private static IEnumerable<string> ProjectFilesBelow(string root)
        => ProjectDirectories.Enumerate(root)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.csproj", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }))
            .Select(Path.GetFullPath)
            .Where(csproj => IsInside(csproj, root));

    private static WebProject? Cloud(string csprojPath)
    {
        string? id;
        try
        {
            id = CsprojUserSecretsId.Read(csprojPath);
        }
        catch (Exception exception) when (exception is XmlException or IOException or UnauthorizedAccessException)
        {
            // A project file that can't be read (not valid XML, locked, without read permission, or a link to a missing file) can't be the web project
            return null;
        }

        return CsprojUserSecretsId.ProjectIdOf(id) is { } projectId ? new WebProject(Path.GetFullPath(csprojPath), id!, projectId) : null;
    }

    /// <summary>
    /// Returns <paramref name="csprojPath" /> when it's inside <paramref name="boundary" />, with symbolic links followed.
    /// </summary>
    /// <param name="csprojPath">The project file.</param>
    /// <param name="boundary">The repository root, or the current directory outside a repository.</param>
    /// <param name="what">How the file was found, for the message: the start of a sentence that ends with "outside {boundary}".</param>
    /// <exception cref="UsageException">The project file is outside <paramref name="boundary" />.</exception>
    private static string Inside(string csprojPath, string boundary, string what)
        => IsInside(csprojPath, boundary)
            ? csprojPath
            : throw new UsageException(
                $"{what} outside {boundary}, so the CLI doesn't use it.",
                "Run the command in the directory of the Umbraco project, and make sure its .umbraco file points at the project in the repository.");

    /// <summary>
    /// Gets the full path with every symbolic link in it followed (like <c>realpath</c>), as far as the path exists.
    /// </summary>
    /// <exception cref="IOException">More than <see cref="MaxLinks" /> links were followed.</exception>
    private static string RealPath(string path, ref int links)
    {
        string full = Path.GetFullPath(path);
        string current = Path.GetPathRoot(full)!;
        foreach (string segment in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (entry.LinkTarget is null)
            {
                continue;
            }

            if (++links > MaxLinks)
            {
                throw new IOException($"Too many symbolic links in {path}.");
            }

            // The target can itself be below a link
            current = RealPath(entry.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? current, ref links);
        }

        return current;
    }

    private static string Describe(IEnumerable<string> csprojPaths, string start)
        => string.Join(", ", csprojPaths.Select(path => Path.GetRelativePath(start, path)).Order(StringComparer.Ordinal));

    private static int Segments(string relativePath)
        => relativePath == "." ? 0 : relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length;

    private static bool SamePath(string a, string b)
        => string.Equals(a.TrimEnd(Path.DirectorySeparatorChar), b.TrimEnd(Path.DirectorySeparatorChar), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
