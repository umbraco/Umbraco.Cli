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

    // \z, not $: $ also matches before a trailing newline
    [GeneratedRegex(@"^--[a-z][a-z0-9]*(-[a-z0-9]+)*\z")]
    private static partial Regex SafeNamePattern();
}
