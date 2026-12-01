namespace Umbraco.Cli.Cloud.Projects;

/// <summary>
/// Walks the directories below a repository root where an Umbraco project can be.
/// </summary>
internal static class ProjectDirectories
{
    /// <summary>
    /// How deep <see cref="Enumerate" /> looks below the repository root.
    /// </summary>
    public const int MaxSearchDepth = 4;

    private static readonly string[] SkippedDirectories = ["bin", "obj", "node_modules"];

    /// <summary>
    /// Gets <paramref name="root" /> and the directories below it, up to <paramref name="depth" /> levels deep, leaving out <c>bin</c>, <c>obj</c>, <c>node_modules</c>,
    /// folders starting with a dot and reparse points.
    /// </summary>
    public static IEnumerable<string> Enumerate(string root, int depth = MaxSearchDepth)
    {
        yield return root;

        if (depth == 0)
        {
            yield break;
        }

        foreach (string child in Directory.EnumerateDirectories(root, "*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
        {
            string name = Path.GetFileName(child);
            if (name.StartsWith('.') is false && SkippedDirectories.Contains(name, StringComparer.OrdinalIgnoreCase) is false)
            {
                foreach (string directory in Enumerate(child, depth - 1))
                {
                    yield return directory;
                }
            }
        }
    }
}
