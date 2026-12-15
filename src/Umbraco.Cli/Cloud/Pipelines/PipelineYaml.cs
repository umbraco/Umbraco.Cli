using System.Text;

namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// Puts values into the generated YAML.
/// </summary>
internal static class PipelineYaml
{
    /// <summary>
    /// The value as a double-quoted YAML string.
    /// </summary>
    /// <exception cref="ArgumentException">The value has a line break.</exception>
    public static string Quote(string value) => $"\"{Escape(value)}\"";

    /// <summary>
    /// The value escaped for a double-quoted YAML string, without the quotes: for a template that has them already.
    /// </summary>
    /// <exception cref="ArgumentException">The value has a line break, which no value the CLI puts in a pipeline should have.</exception>
    public static string Escape(string value)
    {
        if (value.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            throw new ArgumentException("A value in a pipeline can't have a line break.", nameof(value));
        }

        return value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
    }

    /// <summary>
    /// The comment lines that name the Environments the pipeline doesn't deploy to, each ending in <c>\n</c>; empty when it deploys to all of them.
    /// </summary>
    public static string NotDeployedComment(PipelinePlan plan)
    {
        var comment = new StringBuilder();
        if (plan.FlexibleAliases.Count > 0)
        {
            comment.Append("# Not deployed (flexible environments): ").Append(JoinQuoted(plan.FlexibleAliases)).Append('\n');
        }

        if (plan.SkippedAliases.Count > 0)
        {
            comment.Append("# Not deployed (Umbraco Cloud can't deploy to them): ").Append(JoinQuoted(plan.SkippedAliases)).Append('\n');
        }

        return comment.ToString();
    }

    private static string JoinQuoted(IEnumerable<string> aliases) => string.Join(", ", aliases.Select(Quote));
}
