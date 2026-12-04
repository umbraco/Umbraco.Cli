using System.IO.Compression;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Artifacts;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
public class ArtifactZipBuilderTests
{
    private string _directory = null!;
    private Mock<IGit> _git = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        _git = new Mock<IGit>(MockBehavior.Strict);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_directory, recursive: true);

    [Test]
    public async Task ListAndZip_PublishedOutput_ZipsEverythingExceptGit()
    {
        WriteFiles("Umbraco.Core.dll", "wwwroot/css/site.css", "appsettings.json", ".git/config", ".gitignore");

        using ArtifactPackage package = await ListAndZipAsync(type: null);

        Assert.That(package.Type, Is.EqualTo(DeploymentType.Artifact));
        Assert.That(ReadEntries(package), Is.EquivalentTo(new[] { "Umbraco.Core.dll", "wwwroot/css/site.css", "appsettings.json", ".gitignore" }));
    }

    [Test]
    public async Task ListAndZip_SourceCode_ZipsTheFilesGitListsAndTheGitignore()
    {
        WriteFiles("Site.csproj", "Program.cs", ".umbraco", ".gitignore", "bin/Site.dll", "deleted.txt");
        File.Delete(Path.Combine(_directory, "deleted.txt"));
        _git.Setup(x => x.ListFilesAsync(Path.GetFullPath(_directory), It.IsAny<CancellationToken>()))
            .ReturnsAsync(["Site.csproj", "Program.cs", ".umbraco", "deleted.txt"]);

        using ArtifactPackage package = await ListAndZipAsync(type: null);

        Assert.That(package.Type, Is.EqualTo(DeploymentType.Git));
        Assert.That(package.HasDotUmbraco, Is.True);
        Assert.That(ReadEntries(package), Is.EquivalentTo(new[] { "Site.csproj", "Program.cs", ".umbraco", ".gitignore" }));
    }

    [Test]
    public async Task ListAndZip_SourceCode_GitignoreListedByGit_IsZippedOnce()
    {
        WriteFiles("Site.csproj", ".umbraco", ".gitignore");
        _git.Setup(x => x.ListFilesAsync(Path.GetFullPath(_directory), It.IsAny<CancellationToken>()))
            .ReturnsAsync(["Site.csproj", ".umbraco", ".gitignore"]);

        using ArtifactPackage package = await ListAndZipAsync(type: null);

        Assert.That(ReadEntries(package), Is.EquivalentTo(new[] { "Site.csproj", ".umbraco", ".gitignore" }));
    }

    [Test]
    public async Task ListAndZip_PublishedOutput_LeavesOutExcludedFilesAndReportsThem()
    {
        WriteFiles("Umbraco.Core.dll", "appsettings.json", ".env", "umbraco/Data/Umbraco.sqlite.db", "umbraco/Logs/log.json", "umbraco/Data/TEMP/x.tmp");

        ArtifactZipBuilder builder = CreateBuilder();
        ArtifactFiles files = await builder.ListAsync(_directory, type: null, CancellationToken.None);
        using ArtifactPackage package = await builder.ZipAsync(files, maxLength: long.MaxValue, progress: null, CancellationToken.None);

        Assert.That(ReadEntries(package), Is.EquivalentTo(new[] { "Umbraco.Core.dll", "appsettings.json" }));
        Assert.That(files.ExcludedFiles, Is.EquivalentTo(new[] { ".env", "umbraco/Data/Umbraco.sqlite.db", "umbraco/Logs/log.json", "umbraco/Data/TEMP/x.tmp" }));
    }

    [Test]
    public async Task ListAndZip_SourceCode_LeavesOutExcludedFilesThatGitWouldCommit()
    {
        WriteFiles("Site.csproj", ".umbraco", "src/Site/.env.local", "src/Site/appsettings.json");
        _git.Setup(x => x.ListFilesAsync(Path.GetFullPath(_directory), It.IsAny<CancellationToken>()))
            .ReturnsAsync(["Site.csproj", ".umbraco", "src/Site/.env.local", "src/Site/appsettings.json"]);

        ArtifactZipBuilder builder = CreateBuilder();
        ArtifactFiles files = await builder.ListAsync(_directory, type: null, CancellationToken.None);
        using ArtifactPackage package = await builder.ZipAsync(files, maxLength: long.MaxValue, progress: null, CancellationToken.None);

        Assert.That(ReadEntries(package), Is.EquivalentTo(new[] { "Site.csproj", ".umbraco", "src/Site/appsettings.json" }));
        Assert.That(files.ExcludedFiles, Is.EqualTo(new[] { "src/Site/.env.local" }));
    }

    [TestCase(".env", true)]
    [TestCase("src/Site/.env.production", true)]
    [TestCase(".git", true)]
    [TestCase("umbraco/Data/Umbraco.sqlite.db-wal", true)]
    [TestCase("src/Site/umbraco/Logs/UmbracoTraceLog.json", true)]
    [TestCase("backup.git/config", false)]
    [TestCase("my-umbraco/Logs/log.json", false)]
    [TestCase(".environment", false)]
    [TestCase("my.env", false)]
    [TestCase("umbraco/Data/Umbraco.sqlite.db.bak", false)]
    [TestCase("wwwroot/umbraco/Logs.css", false)]
    public void IsExcluded_MatchesTheDenyList(string path, bool expected)
        => Assert.That(ArtifactExclusions.IsExcluded(path), Is.EqualTo(expected));

    [Test]
    public async Task ListAndZip_SourceCodeWithoutDotUmbraco_ReportsIt()
    {
        WriteFiles("Site.csproj");
        _git.Setup(x => x.ListFilesAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(["Site.csproj"]);

        using ArtifactPackage package = await ListAndZipAsync(type: null);

        Assert.That(package.HasDotUmbraco, Is.False);
    }

    [Test]
    public async Task ListAndZip_TypeOverride_SkipsDetection()
    {
        WriteFiles("index.html");

        using ArtifactPackage package = await ListAndZipAsync(DeploymentType.Artifact);

        Assert.That(ReadEntries(package), Is.EqualTo(new[] { "index.html" }));
    }

    [Test]
    public void ListAsync_Undetectable_ThrowsUsageExceptionSuggestingType()
    {
        WriteFiles("index.html");

        UsageException exception = Assert.ThrowsAsync<UsageException>(() => CreateBuilder().ListAsync(_directory, type: null, CancellationToken.None))!;

        Assert.That(exception.Hint, Does.Contain("--type"));
    }

    [Test]
    public async Task ListAsync_ReportsTheFilesAndTheirSizeWithoutZipping()
    {
        // Each file contains its own path, so Umbraco.Core.dll and appsettings.json are 16 bytes each
        WriteFiles("Umbraco.Core.dll", "appsettings.json", ".env");

        ArtifactFiles files = await CreateBuilder().ListAsync(_directory, type: null, CancellationToken.None);

        Assert.That(files.Type, Is.EqualTo(DeploymentType.Artifact));
        Assert.That(files.Files, Is.EquivalentTo(new[] { new ArtifactFile("Umbraco.Core.dll", 16), new ArtifactFile("appsettings.json", 16) }));
        Assert.That(files.ExcludedFiles, Is.EqualTo(new[] { ".env" }));
        Assert.That(files.TotalBytes, Is.EqualTo(32));
    }

    [Test]
    public async Task ZipAsync_ReportsTheBytesZippedAfterEachFile()
    {
        WriteFiles("Umbraco.Core.dll", "appsettings.json");
        ArtifactZipBuilder builder = CreateBuilder();
        ArtifactFiles files = await builder.ListAsync(_directory, type: null, CancellationToken.None);
        var reported = new List<long>();

        using ArtifactPackage package = await builder.ZipAsync(files, maxLength: long.MaxValue, new RecordingProgress(reported), CancellationToken.None);

        Assert.That(reported, Is.EqualTo(new long[] { 16, 32 }));
        Assert.That(ReadEntries(package), Is.EquivalentTo(files.Files.Select(file => file.Path)));
    }

    [Test]
    public async Task ZipAsync_PassingTheLimit_StopsZippingAndDeletesTheZip()
    {
        WriteRandomFiles(1000, "Umbraco.Core.dll", "a.bin", "b.bin", "c.bin");
        string zipDirectory = Path.Combine(_directory, "zips");
        Directory.CreateDirectory(zipDirectory);
        ArtifactZipBuilder builder = new(_git.Object) { TemporaryDirectory = zipDirectory };
        ArtifactFiles files = await builder.ListAsync(_directory, DeploymentType.Artifact, CancellationToken.None);
        var reported = new List<long>();

        UsageException exception = Assert.ThrowsAsync<UsageException>(() => builder.ZipAsync(files, maxLength: 1500, new RecordingProgress(reported), CancellationToken.None))!;

        Assert.That(exception.Message, Does.Contain("at most 1.5 KB"));
        Assert.That(exception.Hint, Does.Contain("node_modules"));
        Assert.That(reported.Last(), Is.LessThan(files.TotalBytes), "zipping stopped before the last file");
        Assert.That(Directory.GetFiles(zipDirectory), Is.Empty);
    }

    [Test]
    public async Task Dispose_DeletesTheTemporaryZip()
    {
        WriteFiles("Umbraco.Core.dll");
        ArtifactPackage package = await ListAndZipAsync(type: null);

        package.Dispose();

        Assert.That(File.Exists(package.ZipPath), Is.False);
    }

    private static List<string> ReadEntries(ArtifactPackage package)
    {
        using ZipArchive zip = ZipFile.OpenRead(package.ZipPath);
        return zip.Entries.Select(entry => entry.FullName).ToList();
    }

    private ArtifactZipBuilder CreateBuilder() => new(_git.Object);

    private async Task<ArtifactPackage> ListAndZipAsync(DeploymentType? type)
    {
        ArtifactZipBuilder builder = CreateBuilder();
        return await builder.ZipAsync(await builder.ListAsync(_directory, type, CancellationToken.None), maxLength: long.MaxValue, progress: null, CancellationToken.None);
    }

    /// <summary>
    /// Writes files of random bytes, which don't compress, so the zip grows by about their size with each file.
    /// </summary>
    private void WriteRandomFiles(int length, params string[] paths)
    {
        foreach (string path in paths)
        {
            File.WriteAllBytes(Path.Combine(_directory, path), Random.Shared.GetItems<byte>(Enumerable.Range(0, 256).Select(value => (byte)value).ToArray(), length));
        }
    }

    private void WriteFiles(params string[] paths)
    {
        foreach (string path in paths)
        {
            string fullPath = Path.Combine(_directory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, path);
        }
    }

    /// <summary>
    /// Records every report synchronously (<see cref="Progress{T}" /> posts them, so they could arrive after the zip is done).
    /// </summary>
    private sealed class RecordingProgress(List<long> reported) : IProgress<long>
    {
        public void Report(long value) => reported.Add(value);
    }
}
