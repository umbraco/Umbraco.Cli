using Microsoft.Extensions.Time.Testing;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Artifacts;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class ArtifactUploaderTests
{
    private static readonly CloudCredentials Credentials = new("p", "k");

    private static readonly Uri UploadUri = new("https://storage.test/artifacts/a-1.zip?sig=s3cr3t-signature");

    // The base64 MD5 hash of the 100 zero bytes in the test zip
    private const string ZipMd5 = "bQuwCVTOt/vuQ2u1WoOXqQ==";

    private static readonly DateTimeOffset Start = new(2026, 12, 2, 14, 0, 0, TimeSpan.Zero);

    private string _zip = null!;
    private Mock<ICloudApiClient> _api = null!;
    private Mock<IArtifactStorageClient> _storage = null!;
    private FakeTimeProvider _timeProvider = null!;
    private Mock<IDotnetCli> _dotnet = null!;
    private string? _publishedTo;

    [SetUp]
    public void SetUp()
    {
        _timeProvider = new FakeTimeProvider(Start);
        _zip = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.zip");
        File.WriteAllBytes(_zip, new byte[100]);
        _api = new Mock<ICloudApiClient>(MockBehavior.Strict);
        _storage = new Mock<IArtifactStorageClient>(MockBehavior.Strict);
        _dotnet = new Mock<IDotnetCli>(MockBehavior.Strict);
        _publishedTo = null;
    }

    [TearDown]
    public void TearDown() => File.Delete(_zip);

    [Test]
    public void DefaultMaxArtifactSize_Is2GiB()
        => Assert.That(ArtifactUploader.DefaultMaxArtifactSize, Is.EqualTo(2147483648));

    [Test]
    public void UploadAsync_LargerThanTheLimit_FailsBeforeUploading()
    {
        ArtifactUploader uploader = CreateUploader(maxArtifactSize: 99);

        UsageException exception = Assert.ThrowsAsync<UsageException>(() => uploader.UploadAsync(Credentials, new ArtifactSource(_zip, null, null, null, null), CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("100 B").And.Contain("at most 99 B"));
        Assert.That(exception.Hint, Does.Contain("node_modules"));
    }

    [Test]
    public async Task UploadAsync_AtTheLimit_UploadsToStorageAndCompletesWithTheChecksum()
    {
        _api.Setup(x => x.CreateArtifactUploadAsync(Credentials, "d", "v", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArtifactUploadTarget("a-1", UploadUri, maxUploadBytes: 100));
        _storage.Setup(x => x.UploadAsync(UploadUri, _zip, It.IsAny<IProgress<long>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _api.Setup(x => x.CompleteArtifactUploadAsync(Credentials, It.Is<ArtifactUploadTarget>(t => t.ArtifactId == "a-1"), ZipMd5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArtifactResponse { ArtifactId = "a-1" });

        ArtifactResponse artifact = (await CreateUploader(maxArtifactSize: 100).UploadAsync(Credentials, new ArtifactSource(_zip, null, null, "d", "v"), CancellationToken.None)).Response;

        Assert.That(artifact.ArtifactId, Is.EqualTo("a-1"));
        _storage.Verify(x => x.UploadAsync(UploadUri, _zip, It.IsAny<IProgress<long>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public void UploadAsync_LargerThanUmbracoCloudsCurrentLimit_FailsBeforeUploadingToStorage()
    {
        // Umbraco Cloud gives its current limit with the upload URL, which can be lower than the CLI's own
        _api.Setup(x => x.CreateArtifactUploadAsync(Credentials, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArtifactUploadTarget("a-1", UploadUri, maxUploadBytes: 99));

        UsageException exception = Assert.ThrowsAsync<UsageException>(() => CreateUploader(ArtifactUploader.DefaultMaxArtifactSize)
            .UploadAsync(Credentials, new ArtifactSource(_zip, null, null, null, null), CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("100 B").And.Contain("at most 99 B"));
        _storage.VerifyNoOtherCalls();
    }

    [Test]
    public async Task UploadAsync_Directory_ReportsWhatIsZippedBeforeZippingAndProgressWhileZipping()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllBytes(Path.Combine(directory, "Umbraco.Core.dll"), new byte[60]);
            File.WriteAllBytes(Path.Combine(directory, "appsettings.json"), new byte[40]);
            File.WriteAllText(Path.Combine(directory, ".env"), "SECRET=1");
            _api.Setup(x => x.CreateArtifactUploadAsync(Credentials, null, null, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ArtifactUploadTarget("a-1", UploadUri, ArtifactUploader.DefaultMaxArtifactSize));
            _storage.Setup(x => x.UploadAsync(UploadUri, It.IsAny<string>(), It.IsAny<IProgress<long>>(), It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);
            _api.Setup(x => x.CompleteArtifactUploadAsync(Credentials, It.Is<ArtifactUploadTarget>(t => t.ArtifactId == "a-1"), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ArtifactResponse { ArtifactId = "a-1" });
            using var stderr = new StringWriter { NewLine = "\n" };

            await CreateUploader(ArtifactUploader.DefaultMaxArtifactSize, stderr).UploadAsync(Credentials, new ArtifactSource(null, directory, null, null, null), CancellationToken.None);

            string[] lines = stderr.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.StartsWith('[') ? line[11..] : line).ToArray();
            Assert.That(lines[0], Is.EqualTo($"Finding the files to deploy in '{directory}'."));
            Assert.That(lines[1], Is.EqualTo($"Zipping '{directory}' for an Artifact deployment (published output): 2 files, 100 B."));
            Assert.That(lines[2], Is.EqualTo("Left out files that are never deployed (environment files, local databases, logs and temporary files): .env."));
            Assert.That(lines[3..6], Is.EqualTo(new[] { "Zipping: 100 B", "Zipping: 60%", "Zipping: 100%" }));
            Assert.That(lines[6], Does.Match(@"^Zipped to \d+ B\.$"));
            Assert.That(lines[7], Does.StartWith("Uploading artifact: uploading"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void UploadAsync_StorageFailsAfterTheUploadUrlExpired_SaysTheUploadTookTooLong()
    {
        var storageFailure = new CliException("Umbraco Cloud's storage refused the upload of the artifact (403 AuthenticationFailed).");
        SetUpUploadThatFails(storageFailure, uploadTakes: TimeSpan.FromMinutes(61));

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreateUploader(ArtifactUploader.DefaultMaxArtifactSize)
            .UploadAsync(Credentials, new ArtifactSource(_zip, null, null, null, null), CancellationToken.None))!;

        Assert.That(exception.Message, Is.EqualTo("The upload URL expired at 15:00:00 UTC, before the upload of the artifact was completed (Umbraco Cloud's storage refused the upload of the artifact (403 AuthenticationFailed))."));
        Assert.That(exception.Hint, Does.Contain("Run the command again").And.Contain("faster connection"));
        Assert.That(exception.InnerException, Is.SameAs(storageFailure));
    }

    [Test]
    public void UploadAsync_StorageFailsBeforeTheUploadUrlExpired_KeepsTheStorageError()
    {
        var storageFailure = new CliException("Could not upload the artifact to Umbraco Cloud's storage: Connection reset.");
        SetUpUploadThatFails(storageFailure, uploadTakes: TimeSpan.FromMinutes(59));

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreateUploader(ArtifactUploader.DefaultMaxArtifactSize)
            .UploadAsync(Credentials, new ArtifactSource(_zip, null, null, null, null), CancellationToken.None))!;

        Assert.That(exception, Is.SameAs(storageFailure));
    }

    [Test]
    public void UploadAsync_StorageFailsWithoutAnExpiry_KeepsTheStorageError()
    {
        var storageFailure = new CliException("Could not upload the artifact to Umbraco Cloud's storage: Connection reset.");
        SetUpUploadThatFails(storageFailure, uploadTakes: TimeSpan.FromHours(2), expires: false);

        CliException exception = Assert.ThrowsAsync<CliException>(() => CreateUploader(ArtifactUploader.DefaultMaxArtifactSize)
            .UploadAsync(Credentials, new ArtifactSource(_zip, null, null, null, null), CancellationToken.None))!;

        Assert.That(exception, Is.SameAs(storageFailure));
    }

    /// <summary>
    /// Sets up an upload URL that expires an hour from now (as by default), unless <paramref name="expires" /> is <see langword="false" />, and an upload to storage that fails after <paramref name="uploadTakes" />.
    /// </summary>
    private void SetUpUploadThatFails(CliException failure, TimeSpan uploadTakes, bool expires = true)
    {
        _api.Setup(x => x.CreateArtifactUploadAsync(Credentials, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArtifactUploadTarget("a-1", UploadUri, ArtifactUploader.DefaultMaxArtifactSize, expires ? Start.AddHours(1) : null));
        _storage.Setup(x => x.UploadAsync(UploadUri, _zip, It.IsAny<IProgress<long>>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                _timeProvider.Advance(uploadTakes);
                return Task.FromException(failure);
            });
    }

    [Test]
    public async Task UploadAsync_Project_PublishesAndUploadsAnArtifact()
    {
        SetUpPublish();
        SetUpUpload();
        using var stderr = new StringWriter { NewLine = "\n" };

        await CreateUploader(ArtifactUploader.DefaultMaxArtifactSize, stderr).UploadAsync(Credentials, ProjectSource(), CancellationToken.None);

        Assert.That(stderr.ToString(), Does.Contain("for an Artifact deployment (published output): 2 files, "));
        _storage.Verify(x => x.UploadAsync(UploadUri, It.IsAny<string>(), It.IsAny<IProgress<long>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task UploadAsync_Project_RemovesThePublishedFolderBeforeUploading()
    {
        SetUpPublish();
        bool? folderExistedWhileUploading = null;
        SetUpUpload(() => folderExistedWhileUploading = Directory.Exists(Path.GetDirectoryName(_publishedTo)));

        await CreateUploader(ArtifactUploader.DefaultMaxArtifactSize).UploadAsync(Credentials, ProjectSource(), CancellationToken.None);

        Assert.That(folderExistedWhileUploading, Is.False);
    }

    [Test]
    public void UploadAsync_PublishFails_RemovesTheFolderAndUploadsNothing()
    {
        SetUpPublish(exitCode: 1);

        Assert.ThrowsAsync<CliException>(() => CreateUploader(ArtifactUploader.DefaultMaxArtifactSize).UploadAsync(Credentials, ProjectSource(), CancellationToken.None));

        Assert.That(Directory.Exists(Path.GetDirectoryName(_publishedTo)), Is.False);
    }

    [Test]
    public void UploadAsync_CancelledWhilePublishing_RemovesTheFolder()
    {
        SetUpPublish(throws: new OperationCanceledException());

        Assert.CatchAsync<OperationCanceledException>(() => CreateUploader(ArtifactUploader.DefaultMaxArtifactSize).UploadAsync(Credentials, ProjectSource(), CancellationToken.None));

        Assert.That(Directory.Exists(Path.GetDirectoryName(_publishedTo)), Is.False);
    }

    [Test]
    public void UploadAsync_CancelledWhileZipping_RemovesTheFolder()
    {
        using var cts = new CancellationTokenSource();
        SetUpPublish(afterWriting: cts.Cancel);

        Assert.CatchAsync<OperationCanceledException>(() => CreateUploader(ArtifactUploader.DefaultMaxArtifactSize).UploadAsync(Credentials, ProjectSource(), cts.Token));

        Assert.That(Directory.Exists(Path.GetDirectoryName(_publishedTo)), Is.False);
    }

    [Test]
    public async Task UploadAsync_FolderCannotBeRemoved_Warns()
    {
        Assume.That(OperatingSystem.IsWindows());
        FileStream? held = null;
        try
        {
            // Zipping can still read the file (FileShare.Read), but the folder can't be deleted while it is open
            SetUpPublish(afterWriting: () => held = new FileStream(Path.Combine(_publishedTo!, "appsettings.json"), FileMode.Open, FileAccess.Read, FileShare.Read));
            SetUpUpload();
            using var stderr = new StringWriter { NewLine = "\n" };

            await CreateUploader(ArtifactUploader.DefaultMaxArtifactSize, stderr).UploadAsync(Credentials, ProjectSource(), CancellationToken.None);

            Assert.That(stderr.ToString(), Does.Contain("Couldn't remove the temporary folder"));
            _storage.Verify(x => x.UploadAsync(UploadUri, It.IsAny<string>(), It.IsAny<IProgress<long>>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            held?.Dispose();
            if (_publishedTo is not null && Directory.GetParent(_publishedTo) is { Exists: true } root)
            {
                root.Delete(recursive: true);
            }
        }
    }

    [Test]
    public async Task UploadAsync_ReadOnlyPublishedFiles_RemovesTheFolderWithoutWarning()
    {
        Assume.That(OperatingSystem.IsWindows());
        SetUpPublish(afterWriting: () => File.SetAttributes(Path.Combine(_publishedTo!, "appsettings.json"), FileAttributes.ReadOnly));
        SetUpUpload();
        using var stderr = new StringWriter { NewLine = "\n" };

        await CreateUploader(ArtifactUploader.DefaultMaxArtifactSize, stderr).UploadAsync(Credentials, ProjectSource(), CancellationToken.None);

        Assert.That(Directory.Exists(Path.GetDirectoryName(_publishedTo)), Is.False);
        Assert.That(stderr.ToString(), Does.Not.Contain("Couldn't remove the temporary folder"));
    }

    private static ArtifactSource ProjectSource()
        => new(null, null, null, null, null) { Project = Path.Combine(Path.GetTempPath(), "Site", "Site.csproj") };

    /// <summary>
    /// Sets up <c>dotnet publish</c> to write two files into its output directory (recording it), then to run <paramref name="afterWriting" />, throw <paramref name="throws" /> or return <paramref name="exitCode" />.
    /// </summary>
    private void SetUpPublish(int exitCode = 0, Exception? throws = null, Action? afterWriting = null)
        => _dotnet.Setup(x => x.PublishAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Action<string>>(), It.IsAny<CancellationToken>()))
            .Returns((string _, string _, string outputDirectory, Action<string> _, CancellationToken _) =>
            {
                _publishedTo = outputDirectory;
                Directory.CreateDirectory(outputDirectory);
                File.WriteAllBytes(Path.Combine(outputDirectory, "Umbraco.Core.dll"), new byte[60]);
                File.WriteAllBytes(Path.Combine(outputDirectory, "appsettings.json"), new byte[40]);
                afterWriting?.Invoke();
                return throws is null ? Task.FromResult(new ProcessResult(exitCode, "", "")) : Task.FromException<ProcessResult>(throws);
            });

    private void SetUpUpload(Action? onUpload = null)
    {
        _api.Setup(x => x.CreateArtifactUploadAsync(Credentials, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArtifactUploadTarget("a-1", UploadUri, ArtifactUploader.DefaultMaxArtifactSize));
        _storage.Setup(x => x.UploadAsync(UploadUri, It.IsAny<string>(), It.IsAny<IProgress<long>>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                onUpload?.Invoke();
                return Task.CompletedTask;
            });
        _api.Setup(x => x.CompleteArtifactUploadAsync(Credentials, It.Is<ArtifactUploadTarget>(t => t.ArtifactId == "a-1"), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArtifactResponse { ArtifactId = "a-1" });
    }

    private ArtifactUploader CreateUploader(long maxArtifactSize, TextWriter? stderr = null)
    {
        var reporter = new PlainReporter(stderr ?? TextWriter.Null, TimeProvider.System, verbose: false);
        var publisher = new ArtifactPublisher(_dotnet.Object, new FakeEnvironment(Path.GetTempPath()), reporter, _timeProvider);
        return new(_api.Object, _storage.Object, publisher, new ArtifactZipBuilder(Mock.Of<IGit>()), reporter, _timeProvider)
        {
            MaxArtifactSize = maxArtifactSize,
        };
    }
}
