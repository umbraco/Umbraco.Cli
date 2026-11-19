using System.Globalization;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Which page of a listing to get: <see cref="Take" /> items after <see cref="Skip" />, or every item when <see cref="All" /> is set (<c>--skip</c>, <c>--take</c> and <c>--all</c>).
/// </summary>
internal sealed record PagingSettings(int Skip, int Take, bool All)
{
    public const int DefaultTake = 20;

    /// <summary>
    /// The page size used to get every item with <c>--all</c>.
    /// </summary>
    public const int AllPageSize = 100;
}

/// <summary>
/// Gets and describes pages of the Umbraco Cloud listings.
/// </summary>
internal static class Paging
{
    /// <summary>
    /// Gets the page of <paramref name="settings" />, or every page when <see cref="PagingSettings.All" /> is set (merged with <paramref name="merge" />).
    /// </summary>
    public static async Task<TPage> GetAsync<TPage, TItem>(
        PagingSettings settings,
        Func<int, int, Task<TPage>> getPage,
        Func<TPage, IReadOnlyList<TItem>> items,
        Func<TPage, int> totalItems,
        Func<TPage, IReadOnlyList<TItem>, TPage> merge)
    {
        if (settings.All is false)
        {
            return await getPage(settings.Skip, settings.Take);
        }

        List<TItem> all = [];
        TPage page;
        do
        {
            page = await getPage(all.Count, PagingSettings.AllPageSize);
            all.AddRange(items(page));
        }
        // An empty page also ends the loop, should the total change (or be wrong) while paging
        while (items(page).Count > 0 && all.Count < totalItems(page));

        return merge(page, all);
    }

    /// <summary>
    /// Describes which items of the total were shown, and how to see the others.
    /// </summary>
    public static string Describe(int skipped, int shown, int total, string singular, string plural)
    {
        if (shown < total)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Showing {skipped + 1}-{skipped + shown} of {total} {plural}. Use --skip and --take, or --all, to see others.");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{total} {(total == 1 ? singular : plural)}.");
    }
}
