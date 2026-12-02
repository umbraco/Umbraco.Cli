using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
internal sealed class CloudCredentialsResolverTests
{
    private const string IdA = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string IdB = "8f2504e0-4f89-11d3-9a0c-0305e82c3302";

    private string _root = null!;
    private FakeEnvironment _environment = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_root, ".git"));
        _environment = new FakeEnvironment(_root) { DataDirectory = Path.Combine(_root, ".data") };
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, recursive: true);

    [Test]
    public void Resolve_RepositoryUserSecretsId_GivesProjectAndStoredKey()
    {
        Csproj("Web.csproj", $"umbraco-cloud-{IdA}");
        Store(IdA, "stored-key");

        CloudCredentials credentials = CloudCredentialsResolver.Resolve(null, _environment);

        Assert.That(credentials, Is.EqualTo(new CloudCredentials(IdA, "stored-key")));
    }

    [Test]
    public void Resolve_EnvironmentVariables_WinOverStored()
    {
        Csproj("Web.csproj", $"umbraco-cloud-{IdA}");
        Store(IdA, "stored-key");
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = IdB.ToUpperInvariant();
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "variable-key";
        Store(IdB, "other-stored-key");

        CloudCredentials credentials = CloudCredentialsResolver.Resolve(null, _environment);

        Assert.That(credentials, Is.EqualTo(new CloudCredentials(IdB, "variable-key")));
    }

    [Test]
    public void Resolve_PathGiven_WinsOverTheRepositoryId()
    {
        Csproj("Web.csproj", $"umbraco-cloud-{IdA}");
        string publish = Directory.CreateDirectory(Path.Combine(_root, "publish")).FullName;
        File.WriteAllText(Path.Combine(publish, UmbracoCloudJsonProjectId.FileName), $$"""{ "Deploy": { "Project": { "Id": "{{IdB}}" } } }""");
        Store(IdA, "key-a");
        Store(IdB, "key-b");

        CloudCredentials credentials = CloudCredentialsResolver.Resolve(null, _environment, uploadDirectory: publish);

        Assert.That(credentials, Is.EqualTo(new CloudCredentials(IdB, "key-b")));
    }

    [Test]
    public void Resolve_SeveralWebProjects_FallsBackToUmbracoCloudJson()
    {
        Csproj("a/A.csproj", $"umbraco-cloud-{IdA}");
        Csproj("b/B.csproj", $"umbraco-cloud-{IdB}");
        File.WriteAllText(Path.Combine(_root, UmbracoCloudJsonProjectId.FileName), $$"""{ "Deploy": { "Project": { "Id": "{{IdB}}" } } }""");
        Store(IdB, "key-b");

        CloudCredentials credentials = CloudCredentialsResolver.Resolve(null, _environment);

        Assert.That(credentials, Is.EqualTo(new CloudCredentials(IdB, "key-b")));
    }

    [Test]
    public void Resolve_NoStoredKey_HintNamesConfigurationConnect()
    {
        Csproj("Web.csproj", $"umbraco-cloud-{IdA}");

        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment))!;

        Assert.That(exception.Hint, Does.StartWith("Run 'umbraco cloud configuration connect'").And.Contain(CloudCredentialsResolver.ApiKeyVariable));
        Assert.That(exception.Message, Does.Contain(IdA));
    }

    [Test]
    public void Resolve_NoProject_HintNamesConfigurationConnect()
    {
        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment))!;

        Assert.That(exception.Hint, Does.StartWith("Run 'umbraco cloud configuration connect'"));
    }

    [Test]
    public void Resolve_NotAGuid_ThrowsUsageException()
    {
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key";

        Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve("not-a-guid", _environment));
    }

    private void Store(string projectId, string apiKey)
        => new CloudCredentialsStore(_environment.DataDirectory).Write(new CloudCredentialsFile { ProjectId = projectId, ApiKey = apiKey });

    private void Csproj(string relativePath, string userSecretsId)
    {
        string path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><UserSecretsId>{userSecretsId}</UserSecretsId></PropertyGroup></Project>");
    }
}
