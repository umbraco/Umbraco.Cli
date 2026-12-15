using System.Text;

namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// Makes Environment aliases into job IDs: GitHub job IDs take letters, digits, <c>-</c> and <c>_</c>, and Azure DevOps stage names only letters, digits and <c>_</c>.
/// The prefix makes them start with a letter, as both require.
/// </summary>
internal static class PipelineJobIds
{
    /// <summary>
    /// Returns an ID for each alias, in the same order. Characters the provider doesn't allow become <c>_</c>, and an ID that clashes with an earlier one
    /// (ignoring case) gets <c>_2</c>, <c>_3</c> and so on.
    /// </summary>
    public static IReadOnlyList<string> Create(IReadOnlyList<string> aliases, PipelineProvider provider)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new List<string>(aliases.Count);
        foreach (string alias in aliases)
        {
            string id = Clean(alias, provider);
            string unique = id;
            for (int suffix = 2; used.Add(unique) is false; suffix++)
            {
                unique = $"{id}_{suffix}";
            }

            ids.Add(unique);
        }

        return ids;
    }

    private static string Clean(string alias, PipelineProvider provider)
    {
        var id = new StringBuilder(provider == PipelineProvider.GitHub ? "deploy-" : "Deploy_");
        foreach (char character in alias)
        {
            bool allowed = char.IsAsciiLetterOrDigit(character) || character == '_' || (character == '-' && provider == PipelineProvider.GitHub);
            id.Append(allowed ? character : '_');
        }

        return id.ToString();
    }
}
