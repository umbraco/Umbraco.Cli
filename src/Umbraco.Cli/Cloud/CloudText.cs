using System.Globalization;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// Formats values of the Umbraco Cloud API for text output.
/// </summary>
internal static class CloudText
{
    /// <summary>
    /// Formats a time in UTC, as <c>dd-MM-yyyy HH:mm</c>.
    /// </summary>
    public static string FormatUtc(DateTimeOffset? time)
        => time?.UtcDateTime.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture) ?? TextTable.Empty;
}
