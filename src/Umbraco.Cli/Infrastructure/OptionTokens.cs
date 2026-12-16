using System.CommandLine;
using System.CommandLine.Parsing;
using System.Text.RegularExpressions;

namespace Umbraco.Cli.Infrastructure;

/// <summary>
/// Reads option names from command-line tokens, for errors that may only name a token when it can't be a value (for example a secret typed on the wrong command).
/// </summary>
internal static partial class OptionTokens
{
    private const int MaxSafeNameLength = 40;

    /// <summary>
    /// The option name of a token: the token up to the first <c>=</c> or <c>:</c>, which separate an option from its value.
    /// </summary>
    public static string GetName(string token)
    {
        int separator = token.IndexOfAny(['=', ':']);
        return separator < 0 ? token : token[..separator];
    }

    /// <summary>
    /// The option name an error message may show for a token, or <see langword="null" /> when it isn't clearly a long option name (it may be a value).
    /// The token is cut at the first <c>=</c> or <c>:</c>; the rest must be a lowercase long option name of at most 40 characters.
    /// </summary>
    public static string? GetSafeName(string token)
    {
        string name = GetName(token);
        return name.Length <= MaxSafeNameLength && SafeNamePattern().IsMatch(name) ? name : null;
    }

    /// <summary>
    /// Gets the command line with long option names written in another case (<c>--Description</c>) written as the option's own name (<c>--description</c>),
    /// as PowerShell users and pipeline tasks may write them; the same array when there's none.
    /// Only a token before the <c>--</c> separator that the parser didn't recognise, or took as an argument of the parsed command (such as the template
    /// options of <c>umbraco new</c>, which take any token), and that is a long name of an option of the parsed command (or a recursive option of its parents)
    /// ignoring case, is changed. A token that is also typed as the value of an option is never changed, so a value is never changed.
    /// Short names (<c>-c</c>) stay case-sensitive, as <c>-c</c> and <c>-C</c> could be different options, and the tokens after <c>--</c> are forwarded
    /// as typed (as by <c>umbraco new</c> to <c>dotnet new</c>).
    /// </summary>
    public static string[] MatchLongNameCase(string[] args, ParseResult parseResult)
    {
        // The parser gives the unmatched tokens as text, not by position, so a token that is the same text as an option's value is left as typed
        HashSet<string> candidates = parseResult.UnmatchedTokens
            .Concat(parseResult.CommandResult.Children.OfType<ArgumentResult>().SelectMany(argument => argument.Tokens).Select(token => token.Value))
            .Where(token => token.StartsWith("--", StringComparison.Ordinal))
            .Except(GetOptionValues(parseResult.CommandResult), StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);
        if (candidates.Count == 0)
        {
            return args;
        }

        List<string> names = GetLongNames(parseResult.CommandResult);
        string[]? matched = null;
        for (int i = 0; i < args.Length && args[i] != "--"; i++)
        {
            string token = args[i];
            if (candidates.Contains(token) is false)
            {
                continue;
            }

            string name = GetName(token);
            string[] options = names.Where(option => string.Equals(option, name, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal).ToArray();
            if (options.Length == 1 && options[0] != name)
            {
                matched ??= (string[])args.Clone();
                matched[i] = options[0] + token[name.Length..];
            }
        }

        return matched ?? args;
    }

    /// <summary>
    /// The values given to the options of a command and its parents.
    /// </summary>
    private static IEnumerable<string> GetOptionValues(CommandResult commandResult)
    {
        for (SymbolResult? result = commandResult; result is not null; result = result.Parent)
        {
            if (result is CommandResult command)
            {
                foreach (OptionResult option in command.Children.OfType<OptionResult>())
                {
                    foreach (Token token in option.Tokens)
                    {
                        yield return token.Value;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The long names (and long aliases) of the options of a command and the recursive options of its parents, such as the global options.
    /// </summary>
    private static List<string> GetLongNames(CommandResult commandResult)
    {
        var names = new List<string>();
        bool own = true;
        for (SymbolResult? result = commandResult; result is not null; result = result.Parent)
        {
            if (result is CommandResult command)
            {
                foreach (Option option in command.Command.Options.Where(option => own || option.Recursive))
                {
                    names.AddRange(new[] { option.Name }.Concat(option.Aliases).Where(name => name.StartsWith("--", StringComparison.Ordinal)));
                }

                own = false;
            }
        }

        return names;
    }

    // \z, not $: $ also matches before a trailing newline
    [GeneratedRegex(@"^--[a-z][a-z0-9]*(-[a-z0-9]+)*\z")]
    private static partial Regex SafeNamePattern();
}
