using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class SlotDecisionCommandsTests
{
    private const string DeploymentId = "d0000000-0000-0000-0000-000000000001";
    private const string DeploymentsPath = "/v2/projects/00000000-0000-0000-0000-000000000001/deployments";

    private FakeEnvironment _environment = null!;
    private FakeHttpMessageHandler _handler = null!;
    private Mock<IPrompter> _prompter = null!;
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
        _prompter = new Mock<IPrompter>(MockBehavior.Strict);
    }

    [TearDown]
    public void TearDown()
    {
        _handler.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public async Task Swap_NonInteractive_SwapsAndWaitsUntilCompleted()
    {
        _handler
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Completed"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo($"Deployment {DeploymentId} to live: Completed."));
        RecordedRequest swap = _handler.Requests[0];
        Assert.That(swap.Uri.AbsolutePath, Is.EqualTo($"{DeploymentsPath}/swap"));
        JsonNode body = JsonNode.Parse(swap.BodyText)!;
        Assert.That(body["targetEnvironmentAlias"]!.GetValue<string>(), Is.EqualTo("live"));
        Assert.That(body["deploymentId"], Is.Null);
        Assert.That(_handler.Requests[1].Uri.AbsolutePath, Is.EqualTo($"{DeploymentsPath}/{DeploymentId}"));
    }

    [Test]
    public async Task Swap_Interactive_ConfirmsWhatGoesLive_AndSendsItAsTheGuard()
    {
        Interactive();
        _prompter.Setup(x => x.ConfirmAsync("Continue?", false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _handler
            .Respond(HttpStatusCode.OK, $$"""{ "data": [{ "id": "{{DeploymentId}}" }] }""")
            .Respond(HttpStatusCode.OK, Deployment("AwaitingSwap", extra: """, "artifactId": "a-1", "commitMessage": "Add the header" """))
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Completed"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain(DeploymentId).And.Contain("a-1").And.Contain("Add the header"));
        Assert.That(_handler.Requests[0].Uri.Query, Does.Contain("includeActive=true").And.Contain("targetEnvironmentAlias=live"));
        Assert.That(JsonNode.Parse(_handler.Requests[2].BodyText)!["deploymentId"]!.GetValue<string>(), Is.EqualTo(DeploymentId));
    }

    [Test]
    public async Task Swap_Interactive_Declined_SendsNothing()
    {
        Interactive();
        _prompter.Setup(x => x.ConfirmAsync("Continue?", false, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _handler
            .Respond(HttpStatusCode.OK, $$"""{ "data": [{ "id": "{{DeploymentId}}" }] }""")
            .Respond(HttpStatusCode.OK, Deployment("AwaitingSwap"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"Swap cancelled; deployment {DeploymentId} still awaits a swap."));
        Assert.That(_handler.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Swap_Interactive_NotAwaitingASwap_SendsNothing()
    {
        Interactive();
        _handler
            .Respond(HttpStatusCode.OK, $$"""{ "data": [{ "id": "{{DeploymentId}}" }] }""")
            .Respond(HttpStatusCode.OK, Deployment("InProgress"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("isn't awaiting a swap (state: InProgress)"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Swap_Interactive_NonInteractiveOption_DoesNotAsk()
    {
        Interactive();
        _handler
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Completed"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--non-interactive", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests[0].Uri.AbsolutePath, Is.EqualTo($"{DeploymentsPath}/swap"));
    }

    [Test]
    public async Task Swap_ConfirmedAfterItExpired_ReportsTheExpiry()
    {
        Interactive();
        _prompter.Setup(x => x.ConfirmAsync("Continue?", false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _handler
            .Respond(HttpStatusCode.OK, $$"""{ "data": [{ "id": "{{DeploymentId}}" }] }""")
            .Respond(HttpStatusCode.OK, Deployment("AwaitingSwap"))
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""")
            .Respond(HttpStatusCode.OK, Deployment("Failed", extra: """, "failureReason": "Expired" """));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.DeploymentFailed), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"Deployment {DeploymentId} wasn't swapped into production."));
        Assert.That(result.Stderr, Does.Contain(SlotFailureReasons.Describe(SlotFailureReasons.Expired)));
        Assert.That(result.Stderr, Does.Not.Contain("No deployment awaits a swap"));
    }

    [Test]
    public async Task Swap_Failed_RolledBack_ExitsDeploymentFailed()
    {
        _handler
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Failed", extra: """, "failureReason": "SwapRolledBack" """));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.DeploymentFailed), result.ToString());
        Assert.That(result.Stderr, Does.Contain("production still runs the previous deployment"));
    }

    [Test]
    public async Task Swap_RerunWithDeploymentId_AfterItWentLive_Succeeds()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""")
            .Respond(HttpStatusCode.OK, Deployment("Completed"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(_handler.Requests[0].BodyText)!["deploymentId"]!.GetValue<string>(), Is.EqualTo(DeploymentId));
        Assert.That(_handler.Requests[1].Uri.AbsolutePath, Is.EqualTo($"{DeploymentsPath}/{DeploymentId}"));
    }

    [Test]
    public async Task Swap_RerunWithDeploymentId_WhileTheSwapIsUnderway_WaitsForIt()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "A swap is already requested." }""")
            .Respond(HttpStatusCode.OK, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Completed"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests, Has.Count.EqualTo(3));
    }

    [Test]
    public async Task Swap_DeploymentIdOfAnotherDeployment_ExitsWithTheConflict()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "Deployment d0000000-0000-0000-0000-000000000002 awaits a swap on live." }""")
            .Respond(HttpStatusCode.OK, Deployment("InProgress"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("d0000000-0000-0000-0000-000000000002 awaits a swap on live"));
    }

    [Test]
    public async Task Swap_DeploymentIdOfADeploymentToAnotherEnvironment_ExitsWithTheConflict()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""")
            .Respond(HttpStatusCode.OK, $$"""{ "deploymentId": "{{DeploymentId}}", "environmentAlias": "dev", "deploymentState": "Completed" }""");

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No deployment awaits a swap on live."));
    }

    [Test]
    public async Task Swap_Interactive_DeploymentIdToAnotherEnvironment_SendsNothing()
    {
        Interactive();
        _handler.Respond(HttpStatusCode.OK, $$"""{ "deploymentId": "{{DeploymentId}}", "environmentAlias": "dev", "deploymentState": "AwaitingSwap" }""");

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"Deployment {DeploymentId} is to dev, not live."));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Reject_NoWait_SaysHowToCheckItWithoutWaiting()
    {
        _handler.Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap"));

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "live", "--no-wait", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"umbraco cloud deployments show {DeploymentId}'"));
        Assert.That(result.Stderr, Does.Not.Contain("--wait").And.Not.Contain("swap -e"));
    }

    [Test]
    public async Task Swap_ConflictWithoutDeploymentId_ExitsWithError()
    {
        _handler.Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""");

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No deployment awaits a swap on live."));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Swap_NoWait_ReturnsOnceAccepted()
    {
        _handler.Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-wait", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"umbraco cloud deployments show {DeploymentId} --wait"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Reject_Rejected_Succeeds()
    {
        Interactive();
        _handler
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap"))
            .Respond(HttpStatusCode.OK, Deployment("Failed", extra: """, "failureReason": "Rejected" """));

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests[0].Uri.AbsolutePath, Is.EqualTo($"{DeploymentsPath}/reject"));
        Assert.That(result.Stderr, Does.Not.Contain("error:"));
    }

    [Test]
    public async Task Reject_LostToASwap_ExitsWithError()
    {
        _handler
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap"))
            .Respond(HttpStatusCode.OK, Deployment("Completed"));

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"A swap was carried out before the reject; deployment {DeploymentId} is live."));
    }

    [TestCase("AddedLater")]
    [TestCase("SwapRollbackFailed")]
    public async Task Reject_UnknownFailureReason_ExitsWithError(string failureReason)
    {
        _handler
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap"))
            .Respond(HttpStatusCode.OK, Deployment("Failed", extra: $$""", "failureReason": "{{failureReason}}" """));

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
    }

    [Test]
    public async Task Reject_RerunWithDeploymentId_AfterExpiry_Succeeds()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""")
            .Respond(HttpStatusCode.OK, Deployment("Failed", extra: """, "failureReason": "Expired" """));

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
    }

    [TestCase("swap")]
    [TestCase("reject")]
    public async Task SwapAndReject_NoEnvironment_ReturnsUsageExitCode(string command)
    {
        CliResult result = await RunAsync("cloud", "deployments", command);

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Swap_DeploymentIdNotAGuid_ReturnsUsageExitCode(bool interactive)
    {
        if (interactive)
        {
            Interactive();
        }

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", "latest");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    private static string Deployment(string state, bool swapRequested = false, string extra = "")
        => $$"""{ "deploymentId": "{{DeploymentId}}", "environmentAlias": "live", "deploymentState": "{{state}}", "swapRequested": {{(swapRequested ? "true" : "false")}}{{extra}} }""";

    private void Interactive()
    {
        _environment.IsInputRedirected = false;
        _environment.IsErrorRedirected = false;
    }

    private Task<CliResult> RunAsync(params string[] args)
        => CliRunner.RunAsync(
            _environment,
            services =>
            {
                services.AddSingleton(new Mock<IGit>().Object);
                services.AddSingleton(_prompter.Object);
                services.AddHttpClient<ICloudApiClient, CloudApiClient>().ConfigurePrimaryHttpMessageHandler(() => _handler);
            },
            args);
}
