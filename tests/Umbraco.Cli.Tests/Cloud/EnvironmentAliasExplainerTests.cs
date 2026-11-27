using System.Net;
using System.Text.Json;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Environments;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class EnvironmentAliasExplainerTests
{
    private const string ProjectId = "00000000-0000-0000-0000-000000000001";
    private static readonly CloudCredentials Credentials = new(ProjectId, "key-1");

    private Mock<ICloudApiClient> _cloudApi = null!;
    private Mock<IReporter> _reporter = null!;

    [SetUp]
    public void SetUp()
    {
        _cloudApi = new Mock<ICloudApiClient>(MockBehavior.Strict);
        _reporter = new Mock<IReporter>();
        Returns(
            Mainline("e1", "dev", next: "e2", canTarget: true),
            Mainline("e3", "live", next: null, canTarget: false),
            Mainline("e2", "stage", next: "e3", canTarget: false),
            new ProjectEnvironment { Id = "e4", Alias = "flex1", Type = EnvironmentTypes.Flexible, CanTarget = true });
    }

    [Test]
    public async Task UnknownAlias_ListsTheAvailableAliasesInPromotionOrder()
    {
        UsageException? exception = await ExplainAsync("test", deploying: false);

        Assert.That(exception, Is.Not.Null);
        Assert.That(exception!.Message, Is.EqualTo($"Umbraco Cloud project {ProjectId} has no environment 'test'."));
        Assert.That(exception.Hint, Is.EqualTo("The available aliases are: dev, stage, live, flex1."));
        Assert.That(exception.ExitCode, Is.EqualTo(ExitCodes.Usage));
    }

    [Test]
    public async Task KnownAliasInAnotherCase_ReturnsNull()
        => Assert.That(await ExplainAsync("LIVE", deploying: false), Is.Null);

    [Test]
    public async Task UntargetableAlias_WhenDeploying_ListsTheTargetableOnes()
    {
        UsageException? exception = await ExplainAsync("live", deploying: true);

        Assert.That(exception, Is.Not.Null);
        Assert.That(exception!.Message, Is.EqualTo($"Environment 'live' of Umbraco Cloud project {ProjectId} can't be deployed to."));
        Assert.That(exception.Hint, Is.EqualTo("Deploy to one of: dev, flex1."));
    }

    [Test]
    public async Task UntargetableAlias_WhenNotDeploying_ReturnsNull()
        => Assert.That(await ExplainAsync("live", deploying: false), Is.Null);

    [Test]
    public async Task TargetableAlias_WhenDeploying_ReturnsNull()
        => Assert.That(await ExplainAsync("flex1", deploying: true), Is.Null);

    [Test]
    public async Task ExtraHint_IsAppended()
    {
        UsageException? exception = await ExplainAsync("test", deploying: true, extraHint: "Artifact a-1 was uploaded; retry with --artifact-id a-1.");

        Assert.That(exception!.Hint, Is.EqualTo("The available aliases are: dev, stage, live, flex1. Artifact a-1 was uploaded; retry with --artifact-id a-1."));
    }

    [Test]
    public async Task NoEnvironments_SaysSo()
    {
        Returns();

        UsageException? exception = await ExplainAsync("test", deploying: false);

        Assert.That(exception!.Hint, Is.EqualTo("The project has no environments."));
    }

    [Test]
    public async Task NoTargetableEnvironment_SaysSo()
    {
        Returns(Mainline("e1", "dev", next: "e3", canTarget: false), Mainline("e3", "live", next: null, canTarget: false));

        UsageException? exception = await ExplainAsync("live", deploying: true);

        Assert.That(exception!.Hint, Is.EqualTo("No environment of this project can be deployed to."));
    }

    [Test]
    public async Task ControlCharactersInAliases_AreNotWritten()
    {
        // The aliases come from Umbraco Cloud and reach the terminal or CI log, like the table's cells
        Returns(Mainline("e1", "dev\u001b[2J", next: null, canTarget: false));

        UsageException? unknown = await ExplainAsync("test", deploying: false);
        UsageException? untargetable = await ExplainAsync("dev\u001b[2J", deploying: true);

        Assert.That(unknown!.Hint, Is.EqualTo("The available aliases are: dev[2J."));
        Assert.That(untargetable!.Message, Is.EqualTo($"Environment 'dev[2J' of Umbraco Cloud project {ProjectId} can't be deployed to."));
    }

    [TestCaseSource(nameof(LookupFailures))]
    public async Task LookupFails_ReturnsNullAndReportsVerbose(Exception failure)
    {
        _cloudApi.Setup(x => x.ListEnvironmentsAsync(Credentials, It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        Assert.That(await ExplainAsync("test", deploying: false), Is.Null);
        _reporter.Verify(x => x.Verbose(It.Is<string>(message => message.Contains("'test'"))), Times.Once);
    }

    [Test]
    public void LookupCancelledByTheCaller_Throws()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        _cloudApi.Setup(x => x.ListEnvironmentsAsync(Credentials, It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException(cancellation.Token));

        Assert.That(
            async () => await new EnvironmentAliasExplainer(_cloudApi.Object, _reporter.Object).ExplainAsync(Credentials, "test", deploying: false, cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    [TestCase(HttpStatusCode.BadRequest, true)]
    [TestCase(HttpStatusCode.NotFound, true)]
    [TestCase(HttpStatusCode.UnprocessableEntity, true)]
    [TestCase(HttpStatusCode.Unauthorized, false)]
    [TestCase(HttpStatusCode.Forbidden, false)]
    [TestCase(HttpStatusCode.Conflict, false)]
    [TestCase(HttpStatusCode.InternalServerError, false)]
    public void MayBeTheAlias(HttpStatusCode statusCode, bool expected)
        => Assert.That(EnvironmentAliasExplainer.MayBeTheAlias(statusCode), Is.EqualTo(expected));

    private static IEnumerable<Exception> LookupFailures()
    {
        yield return new CloudApiException(HttpStatusCode.InternalServerError, "Umbraco Cloud responded 500.");
        yield return new HttpRequestException("No connection.");
        yield return new JsonException("Unexpected end.");
        yield return new FormatException("Unrecognized Guid format.");
        yield return new InvalidOperationException("The request adapter didn't create an HTTP request.");
        yield return new OperationCanceledException("The request timed out.");
    }

    private static ProjectEnvironment Mainline(string id, string alias, string? next, bool canTarget)
        => new() { Id = id, Alias = alias, Type = EnvironmentTypes.Mainline, NextEnvironmentId = next, CanTarget = canTarget };

    private void Returns(params ProjectEnvironment[] environments)
        => _cloudApi
            .Setup(x => x.ListEnvironmentsAsync(Credentials, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectEnvironmentList { ProjectId = ProjectId, Environments = environments });

    private Task<UsageException?> ExplainAsync(string alias, bool deploying, string? extraHint = null)
        => new EnvironmentAliasExplainer(_cloudApi.Object, _reporter.Object).ExplainAsync(Credentials, alias, deploying, CancellationToken.None, extraHint);
}
