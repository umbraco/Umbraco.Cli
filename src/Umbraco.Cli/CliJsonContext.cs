using System.Text.Json.Serialization;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Cloud.Init;
using Umbraco.Cli.Deploy.Configuration;
using Umbraco.Cli.Deploy.Schema;

namespace Umbraco.Cli;

/// <summary>
/// Source-generated JSON metadata for the results written with <c>--output json</c> (a public contract: don't rename properties).
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true,
    WriteIndented = true)]
[JsonSerializable(typeof(ArtifactResponse))]
[JsonSerializable(typeof(ArtifactPage))]
[JsonSerializable(typeof(DeploymentResponse))]
[JsonSerializable(typeof(DeploymentPage))]
[JsonSerializable(typeof(ProjectEnvironmentList))]
[JsonSerializable(typeof(CloudCredentialsFile))]
[JsonSerializable(typeof(InitResult))]
[JsonSerializable(typeof(CloudInitResult))]
[JsonSerializable(typeof(ConfigurationInitResult))]
[JsonSerializable(typeof(ConfigurationPullResult))]
[JsonSerializable(typeof(SchemaDeploymentResult))]
internal sealed partial class CliJsonContext : JsonSerializerContext
{
}
