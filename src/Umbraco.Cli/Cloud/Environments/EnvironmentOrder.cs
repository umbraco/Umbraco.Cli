using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud.Environments;

/// <summary>
/// Orders a project's Environments as the Umbraco Cloud Portal shows them: the mainline promotion chain (for example Development → Staging → Live), then the flexible ones.
/// </summary>
internal static class EnvironmentOrder
{
    /// <summary>
    /// Sorts the Environments by following the mainline chain from its leftmost Environment; mainline Environments the chain doesn't reach follow in the API's order,
    /// then the flexible ones (and any of an unknown type) in the API's order.
    /// </summary>
    public static IReadOnlyList<ProjectEnvironment> Sort(IReadOnlyList<ProjectEnvironment> environments)
    {
        List<ProjectEnvironment> mainline = [.. environments.Where(IsMainline)];
        var sorted = new List<ProjectEnvironment>(environments.Count);
        var visited = new HashSet<ProjectEnvironment>(ReferenceEqualityComparer.Instance);

        // The leftmost one is the first that no other mainline Environment promotes to
        ProjectEnvironment? current = mainline.FirstOrDefault(environment
            => mainline.Any(other => other.NextEnvironmentId is not null && string.Equals(other.NextEnvironmentId, environment.Id, StringComparison.OrdinalIgnoreCase)) is false);
        while (current is not null && visited.Add(current))
        {
            sorted.Add(current);
            string? next = current.NextEnvironmentId;
            current = next is null ? null : mainline.FirstOrDefault(environment => string.Equals(environment.Id, next, StringComparison.OrdinalIgnoreCase));
        }

        sorted.AddRange(mainline.Where(environment => visited.Contains(environment) is false));
        sorted.AddRange(environments.Where(environment => IsMainline(environment) is false));
        return sorted;
    }

    /// <summary>
    /// Joins the aliases of the Environments, for example <c>dev, stage, live</c>, without control characters (they come from Umbraco Cloud, see <see cref="TextTable.Cell" />).
    /// </summary>
    public static string JoinAliases(IEnumerable<ProjectEnvironment> environments) => string.Join(", ", environments.Select(environment => TextTable.Cell(environment.Alias)));

    private static bool IsMainline(ProjectEnvironment environment) => environment.Type == EnvironmentTypes.Mainline;
}
