using System.Collections;

namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// A command result that is a list, such as a page of Deployments: <c>--output tsv</c> writes one row per item rather than one for the result.
/// </summary>
/// <remarks>
/// Implement it explicitly, so its properties aren't written with <c>--output json</c> (a public contract). The items are written with the
/// JSON metadata of <see cref="ItemType" />, which must be in the result's <see cref="System.Text.Json.Serialization.JsonSerializerContext" />.
/// </remarks>
internal interface IListResult
{
    Type ItemType { get; }

    IEnumerable Items { get; }
}
