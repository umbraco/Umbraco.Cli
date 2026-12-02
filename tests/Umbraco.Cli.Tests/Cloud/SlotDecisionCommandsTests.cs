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
    public async Task Swap_ShowsWhatGoesLive_SendsItAsTheGuard_AndWaitsUntilCompleted()
    {
        _handler
            .Respond(HttpStatusCode.OK, $$"""{ "data": [{ "id": "{{DeploymentId}}" }] }""")
            .Respond(HttpStatusCode.OK, Deployment("AwaitingSwap", extra: """, "artifactId": "a-1", "commitMessage": "Add the header" """))
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Completed"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stdout.Trim(), Is.EqualTo($"Deployment {DeploymentId} to live: Completed."));
        Assert.That(result.Stderr, Does.Contain($"Deployment {DeploymentId} (artifact a-1, \"Add the header\"").And.Contain("will be swapped into production on live."));
        Assert.That(_handler.Requests[0].Uri.Query, Does.Contain("includeActive=true").And.Contain("targetEnvironmentAlias=live"));
        RecordedRequest swap = _handler.Requests[2];
        Assert.That(swap.Uri.AbsolutePath, Is.EqualTo($"{DeploymentsPath}/swap"));
        JsonNode body = JsonNode.Parse(swap.BodyText)!;
        Assert.That(body["targetEnvironmentAlias"]!.GetValue<string>(), Is.EqualTo("live"));
        Assert.That(body["deploymentId"]!.GetValue<string>(), Is.EqualTo(DeploymentId));
        Assert.That(_handler.Requests[3].Uri.AbsolutePath, Is.EqualTo($"{DeploymentsPath}/{DeploymentId}"));
    }

    [Test]
    public async Task Swap_InATerminal_DoesNotAsk()
    {
        // The prompter is a strict mock, so any question fails the test
        Interactive();
        AwaitingASwap();
        _handler
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Completed"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(_handler.Requests[2].Uri.AbsolutePath, Is.EqualTo($"{DeploymentsPath}/swap"));
    }

    [Test]
    public async Task Swap_NonInteractiveOption_IsNotAvailable()
    {
        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--non-interactive");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Swap_NotAwaitingASwap_SendsNothing()
    {
        _handler
            .Respond(HttpStatusCode.OK, $$"""{ "data": [{ "id": "{{DeploymentId}}" }] }""")
            .Respond(HttpStatusCode.OK, Deployment("InProgress"));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("isn't awaiting a swap (state: InProgress)"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Swap_NoDeployments_SendsNothing()
    {
        _handler
            .Respond(HttpStatusCode.OK, """{ "data": [] }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No deployment awaits a swap on live."));

        // Only the environments are looked up (to check the alias); nothing is swapped
        Assert.That(_handler.Requests, Has.Count.EqualTo(2));
        Assert.That(_handler.Requests[1].Uri.AbsolutePath, Does.EndWith("/environments"));
    }

    [Test]
    public async Task Swap_ExpiredJustBeforeTheSwap_ReportsTheExpiry()
    {
        AwaitingASwap();
        _handler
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
        AwaitingASwap();
        _handler
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Failed", extra: """, "failureReason": "SwapRolledBack" """));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.DeploymentFailed), result.ToString());
        Assert.That(result.Stderr, Does.Contain("production still runs the previous deployment"));
    }

    [TestCase("SwapRollbackFailed")]
    [TestCase("SwapOutcomeUnknown")]
    [TestCase("AddedLater")]
    public async Task Swap_Failed_ProductionMayRunIt_ExitsWithError(string failureReason)
    {
        AwaitingASwap();
        _handler
            .Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Failed", extra: $$""", "failureReason": "{{failureReason}}" """));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"The swap of deployment {DeploymentId} failed, and production may run it."));
        Assert.That(result.Stderr, Does.Contain(SlotFailureReasons.Describe(failureReason)));
        Assert.That(result.Stderr, Does.Not.Contain("wasn't swapped into production"));
    }

    [Test]
    public async Task Swap_RerunWithDeploymentId_AfterItWentLive_Succeeds()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""")
            .Respond(HttpStatusCode.OK, Deployment("Completed", swapRequested: true));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(JsonNode.Parse(_handler.Requests[0].BodyText)!["deploymentId"]!.GetValue<string>(), Is.EqualTo(DeploymentId));
        Assert.That(_handler.Requests[1].Uri.AbsolutePath, Is.EqualTo($"{DeploymentsPath}/{DeploymentId}"));
    }

    [TestCase("swap", "Completed")]
    [TestCase("swap", "Failed")]
    [TestCase("reject", "Completed")]
    [TestCase("reject", "Failed")]
    public async Task SwapAndReject_DeploymentIdOfADeploymentThatNeverReachedTheSlot_ExitsWithTheConflict(string command, string state)
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""")
            .Respond(HttpStatusCode.OK, Deployment(state));

        CliResult result = await RunAsync("cloud", "deployments", command, "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No deployment awaits a swap on live."));
        Assert.That(result.Stderr, Does.Not.Contain("unknown which deployment").And.Not.Contain("carried out before the reject"));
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
    public async Task Swap_DeploymentIdNotFound_ExitsWithTheConflict()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "Deployment d0000000-0000-0000-0000-000000000002 awaits a swap on live." }""")
            .Respond(HttpStatusCode.NotFound, """{ "title": "Not Found", "detail": "The deployment was not found." }""");

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("d0000000-0000-0000-0000-000000000002 awaits a swap on live"));
        Assert.That(result.Stderr, Does.Not.Contain("was not found"));
    }

    [Test]
    public async Task Swap_DeploymentIdOfADeploymentToAnotherEnvironment_ExitsWithTheConflict()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""")
            .Respond(HttpStatusCode.OK, $$"""{ "deploymentId": "{{DeploymentId}}", "environmentAlias": "dev", "deploymentState": "Completed" }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No deployment awaits a swap on live."));
    }

    [Test]
    public async Task Swap_TheLatestDeploymentIsToAnotherEnvironment_SendsNothing()
    {
        _handler
            .Respond(HttpStatusCode.OK, $$"""{ "data": [{ "id": "{{DeploymentId}}" }] }""")
            .Respond(HttpStatusCode.OK, $$"""{ "deploymentId": "{{DeploymentId}}", "environmentAlias": "dev", "deploymentState": "AwaitingSwap" }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"Deployment {DeploymentId} is to dev, not live."));

        // live exists, so only the environments are looked up; nothing is swapped
        Assert.That(_handler.Requests, Has.Count.EqualTo(3));
        Assert.That(_handler.Requests[2].Uri.AbsolutePath, Does.EndWith("/environments"));
    }

    [Test]
    public async Task Swap_TheLatestDeploymentIsToAnotherEnvironment_RenamedAlias_ListsTheAliases()
    {
        // After a rename, the deployments listed for the old alias carry the new one
        _handler
            .Respond(HttpStatusCode.OK, $$"""{ "data": [{ "id": "{{DeploymentId}}" }] }""")
            .Respond(HttpStatusCode.OK, $$"""{ "deploymentId": "{{DeploymentId}}", "environmentAlias": "live", "deploymentState": "AwaitingSwap" }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "production", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'production'").And.Contain("The available aliases are: dev, live."));
    }

    [Test]
    public async Task Reject_NoWait_SaysHowToCheckItWithoutWaiting()
    {
        _handler.Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", extra: """, "slotUrl": "https://slot.example", "swapExpiresUtc": "2099-01-01T00:00:00Z" """));

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "live", "--no-wait", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"umbraco cloud deployments status --deployment-id {DeploymentId}'"));
        Assert.That(result.Stderr, Does.Not.Contain("--wait").And.Not.Contain("swap -e"));
        Assert.That(result.Stdout, Does.Not.Contain("Check it at").And.Not.Contain("Expires:"));
    }

    [Test]
    public async Task Reject_RerunWithDeploymentId_WhileTheSwapIsUnderway_NoWait_ExitsWithError()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "A swap is already requested." }""")
            .Respond(HttpStatusCode.OK, Deployment("AwaitingSwap", swapRequested: true));

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "live", "--deployment-id", DeploymentId, "--no-wait", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"Deployment {DeploymentId} is being swapped into production; it wasn't rejected."));
        Assert.That(_handler.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task Reject_RerunWithDeploymentId_WhileTheSwapIsUnderway_SucceedsWhenTheSwapFails()
    {
        // Waiting tells whether the swap went through: a swap that failed and was swapped back leaves production as it was
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "A swap is already requested." }""")
            .Respond(HttpStatusCode.OK, Deployment("AwaitingSwap", swapRequested: true))
            .Respond(HttpStatusCode.OK, Deployment("Failed", swapRequested: true, extra: """, "failureReason": "SwapRolledBack" """));

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
    }

    [Test]
    public async Task Reject_ConflictWithoutDeploymentId_ExitsWithError()
    {
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on live." }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "live", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("No deployment awaits a swap on live."));

        // Only the environments are looked up after the conflict (live exists, so the conflict stands)
        Assert.That(_handler.Requests, Has.Count.EqualTo(2));
        Assert.That(_handler.Requests[1].Uri.AbsolutePath, Does.EndWith("/environments"));
    }

    [Test]
    public async Task Swap_NoWait_ReturnsOnceAccepted()
    {
        AwaitingASwap();
        _handler.Respond(HttpStatusCode.Accepted, Deployment("AwaitingSwap", swapRequested: true));

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--no-wait", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        Assert.That(result.Stderr, Does.Contain($"umbraco cloud deployments status --deployment-id {DeploymentId} --wait"));
        Assert.That(_handler.Requests, Has.Count.EqualTo(3));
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

    [Test]
    public async Task Swap_DeploymentIdNotAGuid_ReturnsUsageExitCode()
    {
        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", "latest");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(_handler.Requests, Is.Empty);
    }

    [Test]
    public async Task Swap_UnknownEnvironment_ListsTheAliases()
    {
        _handler
            .Respond(HttpStatusCode.OK, """{ "data": [] }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "test", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'test'").And.Contain("The available aliases are: dev, live."));
    }

    [Test]
    public async Task Reject_UnknownEnvironment_ListsTheAliases()
    {
        _handler
            .Respond(HttpStatusCode.NotFound, """{ "title": "Not Found" }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "test", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'test'"));
        Assert.That(_handler.Requests[1].Uri.AbsolutePath, Is.EqualTo("/v2/projects/00000000-0000-0000-0000-000000000001/environments"));
    }

    [Test]
    public async Task Reject_ConflictForAnUnknownEnvironment_ListsTheAliases()
    {
        // The API answers 409 when nothing awaits a swap on the environment, which is also what a typo looks like
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on test." }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "reject", "-e", "test", "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'test'").And.Contain("The available aliases are: dev, live."));
    }

    [Test]
    public async Task Swap_GuardedConflictForAnUnknownEnvironment_ListsTheAliases()
    {
        // The guarded deployment is to live, so the guard is fine and -e is the typo
        _handler
            .Respond(HttpStatusCode.Conflict, """{ "title": "Conflict", "detail": "No deployment awaits a swap on test." }""")
            .Respond(HttpStatusCode.OK, Deployment("AwaitingSwap"))
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "test", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Usage), result.ToString());
        Assert.That(result.Stderr, Does.Contain("has no environment 'test'"));
    }

    [Test]
    public async Task Swap_UntargetableEnvironment_IsNotAnError()
    {
        // A deployment can't target live, but a swap on live is what the slot is for, so the API's error stands
        _handler
            .Respond(HttpStatusCode.BadRequest, """{ "title": "Bad Request", "detail": "Nothing to swap" }""")
            .Respond(HttpStatusCode.OK, CloudEnvironments.DevAndLive);

        CliResult result = await RunAsync("cloud", "deployments", "swap", "-e", "live", "--deployment-id", DeploymentId, "--no-progress");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Error), result.ToString());
        Assert.That(result.Stderr, Does.Contain("Nothing to swap").And.Not.Contain("can't be deployed to"));
    }

    private static string Deployment(string state, bool swapRequested = false, string extra = "")
        => $$"""{ "deploymentId": "{{DeploymentId}}", "environmentAlias": "live", "deploymentState": "{{state}}", "swapRequested": {{(swapRequested ? "true" : "false")}}{{extra}} }""";

    /// <summary>
    /// Responds to <c>swap</c> finding the Deployment awaiting a swap on live: the latest Deployment, then that Deployment.
    /// </summary>
    private void AwaitingASwap() => _handler
        .Respond(HttpStatusCode.OK, $$"""{ "data": [{ "id": "{{DeploymentId}}" }] }""")
        .Respond(HttpStatusCode.OK, Deployment("AwaitingSwap"));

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
