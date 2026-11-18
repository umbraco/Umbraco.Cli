using System.CommandLine;
using System.CommandLine.Parsing;
using System.Text.RegularExpressions;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud.Init;

/// <summary>
/// The options <c>umbraco cloud init</c> forwards to <c>dotnet new umbraco</c>: only the tokens after the first <c>--</c>.
/// A token given before <c>--</c> may be a value typed on the wrong command (for example a secret), so it's never forwarded, and an error only names it when it's clearly a long option name.
/// </summary>
internal static partial class ForwardedTemplateOptions
{
    private const int MaxSafeNameLength = 40;

    private const string Example = "Options for 'dotnet new umbraco' go after --, e.g. umbraco cloud init --name MySite -- --development-database-type SQLite.";

    /// <summary>
    /// The options the CLI passes to <c>dotnet new umbraco</c> itself, and relies on to find the new project file.
    /// </summary>
    private static readonly string[] ReservedOptions = ["-n", "--name", "-o", "--output"];

    /// <summary>
    /// Returns the values of the template options argument when they all came after the first <c>--</c>.
    /// </summary>
    /// <exception cref="UsageException">A value came before <c>--</c>, or a value after it is one of the options the CLI sets itself.</exception>
    public static IReadOnlyList<string> Get(ParseResult parseResult, Argument<string[]> templateOptions)
    {
        // The parser doesn't record which side of -- an argument value came from, but every token after the first -- binds to this argument
        string[] values = parseResult.GetValue(templateOptions) ?? [];
        int doubleDash = IndexOfDoubleDash(parseResult.Tokens);
        int afterCount = doubleDash < 0 ? 0 : parseResult.Tokens.Count - doubleDash - 1;
        int beforeCount = Math.Max(values.Length - afterCount, 0);
        if (beforeCount > 0)
        {
            throw UnknownOptions(values.Take(beforeCount));
        }

        foreach (string value in values)
        {
            string name = CutAtSeparator(value);
            if (ReservedOptions.Contains(name, StringComparer.Ordinal))
            {
                throw new UsageException(
                    $"{name} can't be passed to 'dotnet new umbraco'.",
                    "Use --name for the project name, and run umbraco cloud init in the directory to create it in.");
            }
        }

        return values;
    }

    /// <summary>
    /// The option name an error message may show for a token given before <c>--</c>, or <see langword="null" /> when it isn't clearly a long option name (it may be a value).
    /// The token is cut at the first <c>=</c> or <c>:</c>; the rest must be a lowercase long option name of at most 40 characters.
    /// </summary>
    internal static string? GetSafeName(string token)
    {
        string name = CutAtSeparator(token);
        return name.Length <= MaxSafeNameLength && SafeNamePattern().IsMatch(name) ? name : null;
    }

    [GeneratedRegex("^--[a-z][a-z0-9]*(-[a-z0-9]+)*$")]
    private static partial Regex SafeNamePattern();

    private static UsageException UnknownOptions(IEnumerable<string> tokens)
    {
        List<string> names = tokens.Select(GetSafeName).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        return names.Count == 0
            ? new UsageException($"Unknown options before --. {Example}")
            : new UsageException($"Unknown option{(names.Count == 1 ? string.Empty : "s")} {string.Join(", ", names)}. {Example}");
    }

    private static int IndexOfDoubleDash(IReadOnlyList<Token> tokens)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type == TokenType.DoubleDash)
            {
                return i;
            }
        }

        return -1;
    }

    private static string CutAtSeparator(string token)
    {
        int separator = token.IndexOfAny(['=', ':']);
        return separator < 0 ? token : token[..separator];
    }
}
