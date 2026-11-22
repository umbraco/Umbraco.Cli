using System.Text.Json.Serialization;

namespace Umbraco.Cli.Cloud.Api;

/// <summary>
/// Source-generated JSON metadata for the Umbraco Cloud API requests that aren't in its OpenAPI document yet (keeps serialization trim- and AOT-compatible).
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LocalDevelopmentValuesResponse))]
[JsonSerializable(typeof(ProjectEnvironmentsResponse))]
internal sealed partial class CloudJsonContext : JsonSerializerContext
{
}
