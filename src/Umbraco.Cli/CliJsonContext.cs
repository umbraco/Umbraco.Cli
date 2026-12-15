using System.Text.Json.Serialization;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Cloud.Configuration;
using Umbraco.Cli.Cloud.Pipelines;
using Umbraco.Cli.Deploy.Configuration;
using Umbraco.Cli.Deploy.Schema;
using Umbraco.Cli.New;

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
[JsonSerializable(typeof(NewResult))]
[JsonSerializable(typeof(ConfigurationConnectResult))]
[JsonSerializable(typeof(ConfigurationPullResult))]
[JsonSerializable(typeof(SchemaDeploymentResult))]
[JsonSerializable(typeof(PipelinesCreateResult))]
internal sealed partial class CliJsonContext : JsonSerializerContext
{
}
