using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Cloud.Artifacts;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class ArtifactUploaderTests
{
    private static readonly CloudCredentials Credentials = new("p", "k");

    private string _zip = null!;
    private Mock<ICloudApiClient> _api = null!;

    [SetUp]
    public void SetUp()
    {
        _zip = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.zip");
        File.WriteAllBytes(_zip, new byte[100]);
        _api = new Mock<ICloudApiClient>(MockBehavior.Strict);
    }

    [TearDown]
    public void TearDown() => File.Delete(_zip);

    [Test]
    public void DefaultMaxArtifactSize_Is256MiB()
        => Assert.That(ArtifactUploader.DefaultMaxArtifactSize, Is.EqualTo(268435456));

    [Test]
    public void UploadAsync_LargerThanTheLimit_FailsBeforeUploading()
    {
        ArtifactUploader uploader = CreateUploader(maxArtifactSize: 99);

        UsageException exception = Assert.ThrowsAsync<UsageException>(() => uploader.UploadAsync(Credentials, new ArtifactSource(_zip, null, null, null, null), requireDotUmbraco: false, CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("100 B").And.Contain("at most 99 B"));
    }

    [Test]
    public async Task UploadAsync_AtTheLimit_Uploads()
    {
        _api.Setup(x => x.UploadArtifactAsync(Credentials, _zip, "d", "v", It.IsAny<IProgress<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ArtifactResponse { ArtifactId = "a-1" });

        ArtifactResponse artifact = await CreateUploader(maxArtifactSize: 100).UploadAsync(Credentials, new ArtifactSource(_zip, null, null, "d", "v"), requireDotUmbraco: false, CancellationToken.None);

        Assert.That(artifact.ArtifactId, Is.EqualTo("a-1"));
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
            _api.Setup(x => x.UploadArtifactAsync(Credentials, It.IsAny<string>(), null, null, It.IsAny<IProgress<long>>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ArtifactResponse { ArtifactId = "a-1" });
            using var stderr = new StringWriter { NewLine = "\n" };

            await CreateUploader(ArtifactUploader.DefaultMaxArtifactSize, stderr).UploadAsync(Credentials, new ArtifactSource(null, directory, null, null, null), requireDotUmbraco: false, CancellationToken.None);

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

    private ArtifactUploader CreateUploader(long maxArtifactSize, TextWriter? stderr = null)
        => new(_api.Object, new ArtifactZipBuilder(Mock.Of<IGit>()), new PlainReporter(stderr ?? TextWriter.Null, TimeProvider.System, verbose: false))
        {
            MaxArtifactSize = maxArtifactSize,
        };
}
