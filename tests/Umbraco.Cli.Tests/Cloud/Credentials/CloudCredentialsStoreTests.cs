using System.Runtime.Versioning;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.Cloud.Credentials;

[TestFixture]
internal sealed class CloudCredentialsStoreTests
{
    private const string Id = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

    private string _directory = null!;
    private CloudCredentialsStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        _store = new CloudCredentialsStore(_directory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Test]
    public void Write_ThenRead_RoundTrips()
    {
        _store.Write(new CloudCredentialsFile { ProjectId = "3F2504E0-4F89-11D3-9A0C-0305E82C3301", ApiKey = "k", PulledKeys = ["A:B"] });

        CloudCredentialsFile? read = _store.Read(Id);

        Assert.That(read, Is.Not.Null);
        Assert.That(read!.ProjectId, Is.EqualTo(Id), "the stored project ID matches the file name");
        Assert.That(read.ApiKey, Is.EqualTo("k"));
        Assert.That(read.PulledKeys, Is.EqualTo(new[] { "A:B" }));
        Assert.That(File.Exists(Path.Combine(_directory, "credentials", $"{Id}.json")), Is.True);
    }

    [Test]
    public void Read_Missing_ReturnsNull() => Assert.That(_store.Read(Id), Is.Null);

    [TestCase("../x")]
    [TestCase("abc")]
    [TestCase("")]
    public void PathFor_NotAGuid_ThrowsUsageException(string projectId)
        => Assert.Throws<UsageException>(() => _store.PathFor(projectId));

    [Test]
    [Platform(Exclude = "Win")]
    [UnsupportedOSPlatform("windows")]
    public void Write_OnUnix_IsUserOnly()
    {
        _store.Write(new CloudCredentialsFile { ProjectId = Id, ApiKey = "k" });

        Assert.That(File.GetUnixFileMode(_store.PathFor(Id)), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        Assert.That(
            File.GetUnixFileMode(Path.Combine(_directory, "credentials")),
            Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
    }

    [Test]
    public void Write_ReplacesAtomically()
    {
        _store.Write(new CloudCredentialsFile { ProjectId = Id, ApiKey = "first" });
        _store.Write(new CloudCredentialsFile { ProjectId = Id, ApiKey = "second" });

        Assert.That(
            Directory.GetFiles(Path.Combine(_directory, "credentials")).Select(Path.GetFileName),
            Is.EqualTo(new[] { $"{Id}.json" }));
        Assert.That(_store.Read(Id)!.ApiKey, Is.EqualTo("second"));
    }
}
