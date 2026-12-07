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
    public void Resolve_FixedIdWithoutStoredFile_IsNotConnected()
    {
        Csproj("Web.csproj", $"umbraco-cloud-{IdA}");

        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment))!;

        Assert.That(exception.Message, Is.EqualTo("Web.csproj isn't connected to Umbraco Cloud on this machine."));
        Assert.That(exception.Hint, Is.EqualTo(CloudCredentialsResolver.ConnectHint));
    }

    [Test]
    public void Resolve_FixedIdWithoutStoredFileButApiKeyVariable_IsNotConnected()
    {
        Csproj("Web.csproj", $"umbraco-cloud-{IdA}");
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "variable-key";

        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment))!;

        Assert.That(exception.Message, Is.EqualTo("Web.csproj isn't connected to Umbraco Cloud on this machine."));
        Assert.That(exception.Hint, Is.EqualTo(CloudCredentialsResolver.ConnectHint));
    }

    [Test]
    public void Resolve_UmbracoCloudJsonOnly_IsNotUsed()
    {
        File.WriteAllText(Path.Combine(_root, UmbracoCloudJsonProjectId.FileName), $$"""{ "Deploy": { "Project": { "Id": "{{IdA}}" } } }""");
        Store(IdA, "key-a");

        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment))!;

        Assert.That(exception.Message, Is.EqualTo("No connected Umbraco Cloud project was found."));
        Assert.That(exception.Hint, Is.EqualTo(CloudCredentialsResolver.ConnectHint));
    }

    [Test]
    public void Resolve_SeveralCloudProjects_ThrowsTheLocatorsError()
    {
        Csproj("a/A.csproj", $"umbraco-cloud-{IdA}");
        Csproj("b/B.csproj", $"umbraco-cloud-{IdB}");
        Store(IdA, "key-a");
        Store(IdB, "key-b");

        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment))!;

        Assert.That(exception.Message, Does.Contain("Several Umbraco Cloud projects").And.Not.Contain("No connected"));
    }

    [Test]
    public void Resolve_ProjectFile_UsesItsOwnConnection()
    {
        Csproj("Web.csproj", $"umbraco-cloud-{IdA}");
        Store(IdA, "key-a");
        string other = Csproj("other/Other.csproj", $"umbraco-cloud-{IdB}");
        Store(IdB, "key-b");

        CloudCredentials credentials = CloudCredentialsResolver.Resolve(null, _environment, other);

        Assert.That(credentials, Is.EqualTo(new CloudCredentials(IdB, "key-b")));
    }

    [Test]
    public void Resolve_ProjectFileNotConnected_IsNotConnected()
    {
        Csproj("Web.csproj", $"umbraco-cloud-{IdA}");
        Store(IdA, "key-a");
        string other = Csproj("other/Other.csproj", "some-other-id");

        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment, other))!;

        Assert.That(exception.Message, Is.EqualTo($"{Path.Combine("other", "Other.csproj")} isn't connected to Umbraco Cloud on this machine."));
        Assert.That(exception.Hint, Is.EqualTo(CloudCredentialsResolver.ConnectHint));
    }

    [Test]
    public void Resolve_SearchDirectory_UsesItsConnectedProject()
    {
        Csproj("Web.csproj", $"umbraco-cloud-{IdA}");
        Store(IdA, "key-a");
        string other = Path.Combine(_root, "other");
        Directory.CreateDirectory(Path.Combine(other, ".git"));
        Csproj("other/src/Other/Other.csproj", $"umbraco-cloud-{IdB}");
        Store(IdB, "key-b");

        CloudCredentials credentials = CloudCredentialsResolver.Resolve(null, _environment, searchDirectory: other);

        Assert.That(credentials, Is.EqualTo(new CloudCredentials(IdB, "key-b")));
    }

    [Test]
    public void Resolve_ProjectWithoutFixedIdInCurrentDirectory_IsNotConnected()
    {
        Csproj("Site.csproj", "some-other-id");

        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment))!;

        Assert.That(exception.Message, Is.EqualTo("Site.csproj isn't connected to Umbraco Cloud on this machine."));
        Assert.That(exception.Hint, Is.EqualTo(CloudCredentialsResolver.ConnectHint));
    }

    [Test]
    public void Resolve_ProjectIdVariable_WinsOverTheProjectFile()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = IdA;
        Store(IdA, "key-a");
        string other = Csproj("other/Other.csproj", $"umbraco-cloud-{IdB}");
        Store(IdB, "key-b");

        CloudCredentials credentials = CloudCredentialsResolver.Resolve(null, _environment, other);

        Assert.That(credentials, Is.EqualTo(new CloudCredentials(IdA, "key-a")));
    }

    [Test]
    public void Resolve_NoStoredKey_HintNamesConfigurationConnect()
    {
        _environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = IdA;

        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment))!;

        Assert.That(exception.Hint, Does.StartWith("Run 'umbraco cloud configuration connect'").And.Contain(CloudCredentialsResolver.ApiKeyVariable));
        Assert.That(exception.Message, Does.Contain(IdA));
    }

    [Test]
    public void Resolve_NoProject_HintNamesConfigurationConnect()
    {
        UsageException exception = Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve(null, _environment))!;

        Assert.That(exception.Message, Is.EqualTo("No connected Umbraco Cloud project was found."));
        Assert.That(exception.Hint, Is.EqualTo(CloudCredentialsResolver.ConnectHint));
    }

    [Test]
    public void Resolve_NotAGuid_ThrowsUsageException()
    {
        _environment.Variables[CloudCredentialsResolver.ApiKeyVariable] = "key";

        Assert.Throws<UsageException>(() => CloudCredentialsResolver.Resolve("not-a-guid", _environment));
    }

    private void Store(string projectId, string apiKey)
        => new CloudCredentialsStore(_environment.DataDirectory).Write(new CloudCredentialsFile { ProjectId = projectId, ApiKey = apiKey });

    private string Csproj(string relativePath, string userSecretsId)
    {
        string path = Path.GetFullPath(Path.Combine(_root, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $"<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><UserSecretsId>{userSecretsId}</UserSecretsId></PropertyGroup></Project>");
        return path;
    }
}
