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

    private const string PrepareHint = "To prepare an existing Umbraco project, use umbraco cloud prepare --project <path>.";

    /// <summary>
    /// The options the CLI passes to <c>dotnet new umbraco</c> itself, and relies on to find the new project file.
    /// </summary>
    private static readonly string[] ReservedOptions = ["-n", "--name", "-o", "--output"];

    /// <summary>
    /// Returns the tokens after the first <c>--</c>, when the values of the template options argument are exactly those tokens.
    /// </summary>
    /// <exception cref="UsageException">A value came before <c>--</c>, or a value after it is one of the options the CLI sets itself.</exception>
    public static IReadOnlyList<string> Get(ParseResult parseResult, Argument<string[]> templateOptions)
    {
        // The parser doesn't record which side of -- an argument value came from, so the forwarded tokens are taken from the tokens after the first --,
        // and the argument's values must end with exactly those tokens: any value before them came before --
        string[] values = parseResult.GetValue(templateOptions) ?? [];
        string[] forwarded = GetTokensAfterDoubleDash(parseResult.Tokens);
        if (values.TakeLast(forwarded.Length).SequenceEqual(forwarded, StringComparer.Ordinal) is false)
        {
            throw UnknownOptions(values);
        }

        if (values.Length > forwarded.Length)
        {
            throw UnknownOptions(values.Take(values.Length - forwarded.Length));
        }

        foreach (string value in forwarded)
        {
            string name = CutAtSeparator(value);
            if (ReservedOptions.Contains(name, StringComparer.Ordinal))
            {
                throw new UsageException(
                    $"{name} can't be passed to 'dotnet new umbraco'.",
                    "Use --name for the project name, and run umbraco cloud init in the directory to create it in.");
            }
        }

        return forwarded;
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

    // \z, not $: $ also matches before a trailing newline
    [GeneratedRegex(@"^--[a-z][a-z0-9]*(-[a-z0-9]+)*\z")]
    private static partial Regex SafeNamePattern();

    private static UsageException UnknownOptions(IEnumerable<string> tokens)
    {
        List<string> names = tokens.Select(GetSafeName).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

        // init used to prepare existing projects with --project, which now belongs to prepare
        string? hint = names.Contains("--project", StringComparer.Ordinal) ? PrepareHint : null;
        return names.Count == 0
            ? new UsageException($"Unknown options before --. {Example}", hint)
            : new UsageException($"Unknown option{(names.Count == 1 ? string.Empty : "s")} {string.Join(", ", names)}. {Example}", hint);
    }

    private static string[] GetTokensAfterDoubleDash(IReadOnlyList<Token> tokens)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type == TokenType.DoubleDash)
            {
                return tokens.Skip(i + 1).Select(token => token.Value).ToArray();
            }
        }

        return [];
    }

    private static string CutAtSeparator(string token)
    {
        int separator = token.IndexOfAny(['=', ':']);
        return separator < 0 ? token : token[..separator];
    }
}
