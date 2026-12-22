using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class EnvironmentsCommandsTests
{
    /// <summary>
    /// A project's environments, deliberately not in promotion order: dev → stage → live, plus a flexible environment.
    /// </summary>
    private const string Environments = """
        {
          "projectId": "00000000-0000-0000-0000-000000000001",
          "deploymentType": "ArtifactDeployment",
          "environments": [
            { "id": "e0000000-0000-0000-0000-000000000003", "alias": "live", "displayName": "Live", "type": "Mainline", "nextEnvironmentId": null, "canTarget": false, "lastCicdDeployment": null },
            { "id": "e0000000-0000-0000-0000-000000000004", "alias": "flex1", "displayName": "Feature", "type": "Flexible", "nextEnvironmentId": null, "canTarget": true, "lastCicdDeployment": null },
            { "id": "e0000000-0000-0000-0000-000000000001", "alias": "dev", "displayName": "Development", "type": "Mainline", "nextEnvironmentId": "e0000000-0000-0000-0000-000000000002", "canTarget": true,
              "lastCicdDeployment": { "deploymentId": "d0000000-0000-0000-0000-000000000001", "artifactId": "a-1", "completedUtc": "2026-11-20T10:00:00Z" } },
            { "id": "e0000000-0000-0000-0000-000000000002", "alias": "stage", "displayName": "Staging", "type": "Mainline", "nextEnvironmentId": "e0000000-0000-0000-0000-000000000003", "canTarget": false, "lastCicdDeployment": null }
          ]
        }
        """;

    private FakeEnvironment _environment = null!;
    private FakeHttpMessageHandler _handler = null!;
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        _environment = new FakeEnvironment(_directory);
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-000000000001";
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key-1";
        _handler = new FakeHttpMessageHandler();
    }

    [TearDown]
    public void TearDown()
    {
        _handler.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public async Task List_SortsByThePromotionChainThenFlexible()
    {
        _handler.Respond(HttpStatusCode.OK, Environments);

        CliResult result = await RunAsync("cloud", "environments", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests.Single().Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/environments"));
        string[] lines = result.Stdout.ReplaceLineEndings("\n").Trim().Split('\n');
        Assert.That(lines, Has.Length.EqualTo(5));
        Assert.That(lines[0], Does.StartWith("Alias").And.Contains("Name").And.Contains("Type").And.Contains("Can deploy").And.EndWith("Last CLI deployment"));
        Assert.That(lines[1], Does.StartWith("dev ").And.Contains("Development").And.Contains("Mainline").And.Contains("yes").And.EndWith("a-1 (20-11-2026 10:00)"));
        Assert.That(lines[2], Does.StartWith("stage ").And.Contains("Staging").And.Contains("no").And.EndWith("-"));
        Assert.That(lines[3], Does.StartWith("live ").And.Contains("Live").And.Contains("no"));
        Assert.That(lines[4], Does.StartWith("flex1 ").And.Contains("Feature").And.Contains("Flexible").And.Contains("yes"));

        // No environment has a deployment slot (or Umbraco Cloud doesn't say), so there's no column of dashes
        Assert.That(lines[0], Does.Not.Contain("Slot"));
    }

    [Test]
    public async Task List_DeploymentSlots_ShowWhatIsInThem()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "environments": [
                { "id": "e0000000-0000-0000-0000-000000000001", "alias": "dev", "type": "Mainline", "nextEnvironmentId": "e0000000-0000-0000-0000-000000000002", "canTarget": true,
                  "deploymentSlot": { "slotName": "warmup", "previewUrl": "https://dev-warmup.example.com", "deployment": null } },
                { "id": "e0000000-0000-0000-0000-000000000002", "alias": "stage", "type": "Mainline", "nextEnvironmentId": "e0000000-0000-0000-0000-000000000003", "canTarget": true,
                  "deploymentSlot": { "slotName": "warmup", "deployment": { "deploymentId": "d0000000-0000-0000-0000-000000000002", "state": "WarmingUp", "createdUtc": "2026-11-26T10:00:00Z" } } },
                { "id": "e0000000-0000-0000-0000-000000000003", "alias": "live", "type": "Mainline", "nextEnvironmentId": null, "canTarget": true,
                  "lastCicdDeployment": { "deploymentId": "d0000000-0000-0000-0000-000000000009", "artifactId": "a-1", "completedUtc": "2026-11-23T14:24:00Z" },
                  "deploymentSlot": { "slotName": "warmup", "deployment": { "deploymentId": "d0000000-0000-0000-0000-000000000001", "artifactId": "a-2", "state": "AwaitingSwap",
                    "createdUtc": "2026-11-26T10:00:00Z", "swapExpiresUtc": "2026-11-26T12:00:00Z" } } },
                { "id": "e0000000-0000-0000-0000-000000000004", "alias": "flex1", "type": "Flexible", "canTarget": true, "deploymentSlot": null }
              ]
            }
            """);

        CliResult result = await RunAsync("cloud", "environments", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        string[] lines = result.Stdout.ReplaceLineEndings("\n").Trim().Split('\n');

        // The slot follows the latest deployment, so what production got and what awaits the swap read side by side
        Assert.That(lines[0], Does.Match(@"Last CLI deployment +Slot$"));
        Assert.That(lines[1], Does.StartWith("dev ").And.EndWith("empty"));
        Assert.That(lines[2], Does.StartWith("stage ").And.EndWith("WarmingUp"));
        Assert.That(lines[3], Does.StartWith("live ").And.Contains("a-1 (23-11-2026 14:24)").And.EndWith("a-2 (AwaitingSwap, expires 26-11-2026 12:00)"));
        Assert.That(lines[4], Does.StartWith("flex1 ").And.EndWith("-"));
    }

    [Test]
    public async Task List_Json_IncludesTheDeploymentSlot()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "environments": [
                { "alias": "live", "type": "Mainline", "canTarget": true,
                  "deploymentSlot": { "slotName": "warmup", "previewUrl": "https://live-warmup.example.com",
                    "deployment": { "deploymentId": "d0000000-0000-0000-0000-000000000001", "state": "AwaitingSwap", "createdUtc": "2026-11-26T10:00:00Z", "swapExpiresUtc": "2026-11-26T12:00:00Z" } } }
              ]
            }
            """);

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode slot = JsonNode.Parse(result.Stdout)!["environments"]![0]!["deploymentSlot"]!;
        Assert.That(slot["previewUrl"]!.GetValue<string>(), Is.EqualTo("https://live-warmup.example.com"));
        Assert.That(slot["deployment"]!["state"]!.GetValue<string>(), Is.EqualTo("AwaitingSwap"));
        Assert.That(slot["deployment"]!["deploymentId"]!.GetValue<string>(), Is.EqualTo("d0000000-0000-0000-0000-000000000001"));
    }

    [Test]
    public async Task List_Json_WritesTheSortedEnvironments()
    {
        _handler.Respond(HttpStatusCode.OK, Environments);

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["projectId"]!.GetValue<string>(), Is.EqualTo("00000000-0000-0000-0000-000000000001"));
        JsonArray environments = json["environments"]!.AsArray();
        Assert.That(environments.Select(environment => environment!["alias"]!.GetValue<string>()), Is.EqualTo(new[] { "dev", "stage", "live", "flex1" }));
        Assert.That(environments[0]!["canTarget"]!.GetValue<bool>(), Is.True);
        Assert.That(environments[0]!["type"]!.GetValue<string>(), Is.EqualTo("Mainline"));
        Assert.That(environments[0]!["lastCicdDeployment"]!["artifactId"]!.GetValue<string>(), Is.EqualTo("a-1"));
        Assert.That(environments[1]!.AsObject().ContainsKey("lastCicdDeployment"), Is.False);
    }

    [Test]
    public async Task List_Json_HasNoDeploymentType()
    {
        // The output is a public contract, and the deployment type the response carries isn't part of it
        _handler.Respond(HttpStatusCode.OK, Environments);

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(result.Stdout)!.AsObject().ContainsKey("deploymentType"), Is.False);
    }

    [Test]
    public async Task List_NoEnvironments_SaysSo()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "projectId": "00000000-0000-0000-0000-000000000001", "environments": [] }""");

        CliResult result = await RunAsync("cloud", "environments", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo("Umbraco Cloud project 00000000-0000-0000-0000-000000000001 has no environments."));
    }

    [Test]
    public async Task List_BrokenChain_KeepsApiOrderForTheRest()
    {
        _handler.Respond(HttpStatusCode.OK, """
            {
              "environments": [
                { "id": "e0000000-0000-0000-0000-00000000000a", "alias": "a", "type": "Mainline", "nextEnvironmentId": "e0000000-0000-0000-0000-00000000000b", "canTarget": true },
                { "id": "e0000000-0000-0000-0000-00000000000c", "alias": "c", "type": "Mainline", "nextEnvironmentId": null, "canTarget": false },
                { "id": "e0000000-0000-0000-0000-00000000000b", "alias": "b", "type": "Mainline", "nextEnvironmentId": "e0000000-0000-0000-0000-0000000000ff", "canTarget": false }
              ]
            }
            """);

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonArray environments = JsonNode.Parse(result.Stdout)!["environments"]!.AsArray();
        Assert.That(environments.Select(environment => environment!["alias"]!.GetValue<string>()), Is.EqualTo(new[] { "a", "b", "c" }));
    }

    [Test]
    public async Task List_Unauthorized_ReturnsAuthenticationExitCode()
    {
        _handler.Respond(HttpStatusCode.Unauthorized);

        CliResult result = await RunAsync("cloud", "environments", "list");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.AuthenticationFailed), result.ToString());
    }

    [TestCase("yaml")]
    [TestCase("yml")]
    public async Task List_YamlOutput_WritesTheEnvironments(string format)
    {
        _handler.Respond(HttpStatusCode.OK, Environments);

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", format);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Does.StartWith("projectId: 00000000-0000-0000-0000-000000000001\nenvironments:\n- id: e0000000-0000-0000-0000-000000000001\n  alias: dev\n"));
        Assert.That(result.Stdout, Does.Contain("  lastCicdDeployment:\n    deploymentId: d0000000-0000-0000-0000-000000000001\n    artifactId: a-1\n    completedUtc: \"2026-11-20T10:00:00+00:00\"\n"));
        Assert.That(result.Stdout, Does.EndWith("- id: e0000000-0000-0000-0000-000000000004\n  alias: flex1\n  displayName: Feature\n  type: Flexible\n  canTarget: true\n"));
        Assert.That(result.Stdout, Does.Not.Contain("\r"));
    }

    [Test]
    public async Task List_TsvOutput_WritesAHeaderAndOneRowPerEnvironment()
    {
        _handler.Respond(HttpStatusCode.OK, Environments);

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", "tsv");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Is.EqualTo(
            "id\talias\tdisplayName\ttype\tnextEnvironmentId\tcanTarget\n" +
            "e0000000-0000-0000-0000-000000000001\tdev\tDevelopment\tMainline\te0000000-0000-0000-0000-000000000002\ttrue\n" +
            "e0000000-0000-0000-0000-000000000002\tstage\tStaging\tMainline\te0000000-0000-0000-0000-000000000003\tfalse\n" +
            "e0000000-0000-0000-0000-000000000003\tlive\tLive\tMainline\t\tfalse\n" +
            "e0000000-0000-0000-0000-000000000004\tflex1\tFeature\tFlexible\t\ttrue\n"));
    }

    [Test]
    public async Task List_TsvOutput_NoEnvironments_WritesOnlyTheHeader()
    {
        _handler.Respond(HttpStatusCode.OK, """{ "projectId": "00000000-0000-0000-0000-000000000001", "environments": [] }""");

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", "tsv");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Is.EqualTo("id\talias\tdisplayName\ttype\tnextEnvironmentId\tcanTarget\n"));
    }

    [Test]
    public async Task List_Json_HasNoListProperties()
    {
        // The list marker that -o tsv uses is implemented explicitly, so it isn't part of the JSON contract
        _handler.Respond(HttpStatusCode.OK, Environments);

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", "json");

        Assert.That(JsonNode.Parse(result.Stdout)!.AsObject().Select(property => property.Key), Is.EqualTo(new[] { "projectId", "environments" }));
    }

    [Test]
    public async Task List_NoneOutput_WritesNothingToStdout()
    {
        _handler.Respond(HttpStatusCode.OK, Environments);

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", "none");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout, Is.Empty);
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task List_NoneOutput_Failure_KeepsExitCodeAndStderr()
    {
        _handler.Respond(HttpStatusCode.Unauthorized);

        CliResult result = await RunAsync("cloud", "environments", "list", "-o", "none");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.AuthenticationFailed), result.ToString());
        Assert.That(result.Stdout, Is.Empty);
        Assert.That(result.Stderr, Is.Not.Empty);
    }

    private Task<CliResult> RunAsync(params string[] args)
        => CliRunner.RunAsync(
            _environment,
            services => services.AddHttpClient<ICloudApiClient, CloudApiClient>().ConfigurePrimaryHttpMessageHandler(() => _handler),
            args);
}
