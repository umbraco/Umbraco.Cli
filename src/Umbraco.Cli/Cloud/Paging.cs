using System.Globalization;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Which page of a listing to get: <see cref="Take" /> items after <see cref="Skip" /> (<c>--skip</c> and <c>--take</c>).
/// </summary>
internal sealed record PagingSettings(int Skip, int Take)
{
    public const int DefaultTake = 20;

    /// <summary>
    /// The most items <c>--take</c> can get in one request, so a listing can't ask the Umbraco Cloud API for everything at once.
    /// </summary>
    public const int MaxTake = 100;
}

/// <summary>
/// Describes pages of the Umbraco Cloud listings.
/// </summary>
internal static class Paging
{
    /// <summary>
    /// Describes which items of the total were shown, and how to get the next page, from the <c>--skip</c> and <c>--take</c> that were given
    /// (not the server's <c>skippedItems</c>, which is 0 when the server leaves it out).
    /// </summary>
    public static string Describe(PagingSettings paging, int shown, int total, string singular, string plural)
    {
        if (paging.Skip == 0 && shown >= total)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{total} {(total == 1 ? singular : plural)}.");
        }

        string description = string.Create(CultureInfo.InvariantCulture, $"Showing {paging.Skip + 1}-{paging.Skip + shown} of {total} {plural}.");
        int next = paging.Skip + shown;
        if (next >= total)
        {
            return description;
        }

        // Repeat a non-default --take, so the next page has the same size
        string take = paging.Take == PagingSettings.DefaultTake ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" --take {paging.Take}");
        return string.Create(CultureInfo.InvariantCulture, $"{description} Use --skip {next}{take} to see the next page.");
    }
}
