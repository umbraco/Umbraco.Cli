using System.Text.Json.Nodes;
using NUnit.Framework;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

/// <summary>
/// Runs against the real Umbraco Cloud API. Opt-in: skipped unless UMBRACO_CLOUD_PROJECT_ID and UMBRACO_CLOUD_API_KEY are set (and never run in CI).
/// </summary>
/// <remarks>
/// The deployment test additionally needs UMBRACO_CLOUD_TEST_ARTIFACT (a zip that is valid for the project) and UMBRACO_CLOUD_TEST_ENVIRONMENT (the alias to deploy to).
/// The deployment slot tests need UMBRACO_CLOUD_TEST_ARTIFACT and UMBRACO_CLOUD_TEST_SLOT_ENVIRONMENT (the alias of an environment with a deployment slot); each deploys there.
/// UMBRACO_CLOUD_API_URL can point the tests at a non-production API.
/// </remarks>
[TestFixture]
[Category("Smoke")]
public class CloudSmokeTests
{
    private readonly IEnvironment _environment = new SystemEnvironment();

    [SetUp]
    public void SetUp()
    {
        if (string.IsNullOrEmpty(_environment.GetVariable("UMBRACO_CLOUD_PROJECT_ID")) || string.IsNullOrEmpty(_environment.GetVariable("UMBRACO_CLOUD_API_KEY")))
        {
            Assert.Ignore("Set UMBRACO_CLOUD_PROJECT_ID and UMBRACO_CLOUD_API_KEY to run the Umbraco Cloud smoke tests.");
        }
    }

    [Test]
    public async Task Credentials_AreAccepted()
    {
        // An unknown deployment is not found (404, exit code 1) rather than unauthorized (401, exit code 5)
        CliResult result = await CliRunner.RunAsync(_environment, null, "cloud", "deployments", "show", Guid.Empty.ToString(), "--no-progress");

        Assert.That(result.ExitCode, Is.Not.EqualTo(ExitCodes.AuthenticationFailed), result.ToString());
    }

    [Test]
    public async Task Deploy_UploadsAndDeploysTheTestArtifact()
    {
        string? artifact = _environment.GetVariable("UMBRACO_CLOUD_TEST_ARTIFACT");
        string? environment = _environment.GetVariable("UMBRACO_CLOUD_TEST_ENVIRONMENT");
        if (string.IsNullOrEmpty(artifact) || string.IsNullOrEmpty(environment))
        {
            Assert.Ignore("Set UMBRACO_CLOUD_TEST_ARTIFACT and UMBRACO_CLOUD_TEST_ENVIRONMENT to run the deployment smoke test.");
        }

        CliResult result = await CliRunner.RunAsync(
            _environment,
            null,
            "cloud",
            "deployments",
            "deploy",
            "--file",
            artifact,
            "--environment",
            environment,
            "--message",
            "Umbraco CLI smoke test",
            "--no-progress",
            "-o",
            "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
    }

    [Test]
    public async Task DeployToSlot_ThenSwap_GoesLive()
    {
        (string environment, string deploymentId) = await DeployToSlotAsync();

        CliResult swap = await CliRunner.RunAsync(_environment, null, "cloud", "deployments", "swap", "-e", environment, "--deployment-id", deploymentId, "--non-interactive", "--no-progress", "-o", "json");

        Assert.That(swap.ExitCode, Is.EqualTo(ExitCodes.Success), swap.ToString());
        Assert.That(JsonNode.Parse(swap.Stdout)!["deploymentState"]!.GetValue<string>(), Is.EqualTo("Completed"));
    }

    [Test]
    public async Task DeployToSlot_ThenReject_LeavesProductionAsItWas()
    {
        (string environment, string deploymentId) = await DeployToSlotAsync();

        CliResult reject = await CliRunner.RunAsync(_environment, null, "cloud", "deployments", "reject", "-e", environment, "--deployment-id", deploymentId, "--no-progress", "-o", "json");

        Assert.That(reject.ExitCode, Is.EqualTo(ExitCodes.Success), reject.ToString());
        JsonNode json = JsonNode.Parse(reject.Stdout)!;
        Assert.That(json["deploymentState"]!.GetValue<string>(), Is.EqualTo("Failed"));
        Assert.That(json["failureReason"]!.GetValue<string>(), Is.EqualTo("Rejected"));
    }

    /// <summary>
    /// Deploys the test artifact to the deployment slot of the slot environment, and checks it awaits a swap with a URL to check it at.
    /// </summary>
    private async Task<(string Environment, string DeploymentId)> DeployToSlotAsync()
    {
        string? artifact = _environment.GetVariable("UMBRACO_CLOUD_TEST_ARTIFACT");
        string? environment = _environment.GetVariable("UMBRACO_CLOUD_TEST_SLOT_ENVIRONMENT");
        if (string.IsNullOrEmpty(artifact) || string.IsNullOrEmpty(environment))
        {
            Assert.Ignore("Set UMBRACO_CLOUD_TEST_ARTIFACT and UMBRACO_CLOUD_TEST_SLOT_ENVIRONMENT to run the deployment slot smoke tests.");
        }

        CliResult deploy = await CliRunner.RunAsync(
            _environment,
            null,
            "cloud",
            "deployments",
            "deploy",
            "--file",
            artifact,
            "--environment",
            environment,
            "--slot",
            "--message",
            "Umbraco CLI smoke test (deployment slot)",
            "--no-progress",
            "-o",
            "json");

        Assert.That(deploy.ExitCode, Is.EqualTo(ExitCodes.Success), deploy.ToString());
        JsonNode json = JsonNode.Parse(deploy.Stdout)!;
        Assert.That(json["deploymentState"]!.GetValue<string>(), Is.EqualTo("AwaitingSwap"));
        Assert.That(json["slotUrl"]?.GetValue<string>(), Is.Not.Null.And.Not.Empty);
        return (environment, json["deploymentId"]!.GetValue<string>());
    }
}
