using System.Runtime.Versioning;
using System.Text;
using NUnit.Framework;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.UserSecrets;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
public class UserSecretsFileTests
{
    private string _directory = null!;

    [SetUp]
    public void SetUp() => _directory = Directory.CreateTempSubdirectory("umbraco-cli-secrets-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_directory, recursive: true);

    [Test]
    public void For_AppDataSet_UsesMicrosoftUserSecrets()
    {
        var environment = new FakeEnvironment();
        environment.Variables["APPDATA"] = "/x";

        Assert.That(UserSecretsPath.For("umbraco-cloud-1", environment), Is.EqualTo(Path.Combine("/x", "Microsoft", "UserSecrets", "umbraco-cloud-1", "secrets.json")));
    }

    [Test]
    public void For_NoAppData_UsesHomeDotMicrosoft()
    {
        var environment = new FakeEnvironment();
        environment.Variables.Remove("APPDATA");
        environment.Variables["HOME"] = "/h";

        Assert.That(UserSecretsPath.For("umbraco-cloud-1", environment), Is.EqualTo(Path.Combine("/h", ".microsoft", "usersecrets", "umbraco-cloud-1", "secrets.json")));
    }

    [TestCase("..")]
    [TestCase(".")]
    [TestCase("a/b")]
    [TestCase("a\\b")]
    [TestCase("/a")]
    [TestCase("\\a")]
    [TestCase("\0a")]
    [TestCase("")]
    [TestCase(".. ")]
    [TestCase("... ")]
    [TestCase("a.")]
    [TestCase(" ")]
    public void For_InvalidId_Throws(string id)
    {
        Assert.That(UserSecretsPath.IsValidId(id), Is.False);
        Assert.Throws<CliException>(() => UserSecretsPath.For(id, new FakeEnvironment()));
    }

    [Test]
    public void Load_EmptyFile_IsAnEmptyObject()
    {
        string path = Write("  \n");

        Assert.That(UserSecretsFile.Load(path).Flatten(), Is.Empty);
    }

    [Test]
    public void Load_Missing_IsAnEmptyObject()
        => Assert.That(UserSecretsFile.Load(Path.Combine(_directory, "missing.json")).Flatten(), Is.Empty);

    [Test]
    public void Set_NewKey_AddsFlatAtTopLevel()
    {
        string path = Write("{}");
        var file = UserSecretsFile.Load(path);

        file.Set("Umbraco:CMS:X", "1");
        file.Save(path);

        string text = File.ReadAllText(path);
        Assert.That(UserSecretsFile.Load(path).Flatten()["Umbraco:CMS:X"], Is.EqualTo("1"));
        Assert.That(text, Does.Contain("\"Umbraco:CMS:X\": \"1\""));
    }

    [Test]
    public void Set_KeyExistsNested_ReplacesInPlace()
    {
        string path = Write("""{"Umbraco":{"CMS":{"X":"old"}}}""");
        var file = UserSecretsFile.Load(path);

        file.Set("Umbraco:CMS:X", "new");
        file.Save(path);

        Assert.That(File.ReadAllText(path), Does.Not.Contain("\"Umbraco:CMS:X\""));
        Assert.That(UserSecretsFile.Load(path).Flatten(), Is.EqualTo(new Dictionary<string, string> { ["Umbraco:CMS:X"] = "new" }));
    }

    [Test]
    public void Set_KeyExistsMixedAndDifferentCase_ReplacesInPlace()
    {
        string path = Write("""{"umbraco:cms":{"x":"old"}}""");
        var file = UserSecretsFile.Load(path);

        file.Set("Umbraco:CMS:X", "new");
        file.Save(path);

        Assert.That(File.ReadAllText(path), Does.Not.Contain("\"Umbraco:CMS:X\""));
        Assert.That(UserSecretsFile.Load(path).Flatten(), Is.EqualTo(new Dictionary<string, string> { ["umbraco:cms:x"] = "new" }));
    }

    [Test]
    public void Remove_NestedKey_RemovesIt()
    {
        string path = Write("""{"Umbraco":{"CMS":{"X":"1","Y":"2"}}}""");
        var file = UserSecretsFile.Load(path);

        Assert.That(file.Remove("umbraco:cms:x"), Is.True);

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["Umbraco:CMS:Y"] = "2" }));
    }

    [Test]
    public void Remove_Missing_ReturnsFalse()
    {
        var file = UserSecretsFile.Load(Write("""{"A":"1"}"""));

        Assert.That(file.Remove("Umbraco:CMS:X"), Is.False);
        Assert.That(file.Flatten(), Has.Count.EqualTo(1));
    }

    [Test]
    public void Save_KeepsCommentsAndBom()
    {
        string path = Path.Combine(_directory, "nested", "secrets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("{\n  // mine\n  \"Mine\": \"1\"\n}")]);
        var file = UserSecretsFile.Load(path);

        file.Set("Umbraco:CMS:X", "2");
        file.Save(path);

        byte[] bytes = File.ReadAllBytes(path);
        string text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.That(bytes[..3], Is.EqualTo((byte[])[0xEF, 0xBB, 0xBF]));
        Assert.That(text, Does.Contain("// mine"));
        Assert.That(text, Does.Contain("\"Mine\": \"1\""));
        Assert.That(text, Does.Contain("\"Umbraco:CMS:X\": \"2\""));
    }

    [Test]
    public void Save_MissingFolder_CreatesIt()
    {
        string path = Path.Combine(_directory, "a", "b", "secrets.json");
        var file = UserSecretsFile.Load(path);

        file.Set("K", "v");
        file.Save(path);

        Assert.That(UserSecretsFile.Load(path).Flatten()["K"], Is.EqualTo("v"));
    }

    [Test]
    [Platform(Exclude = "Win")]
    [UnsupportedOSPlatform("windows")]
    public void Save_OnUnix_NewFileAndFolderAreUserOnly()
    {
        string folder = Path.Combine(_directory, "umbraco-cloud-1");
        string path = Path.Combine(folder, "secrets.json");
        var file = UserSecretsFile.Load(path);

        file.Set("K", "v");
        file.Save(path);

        Assert.That(File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
        Assert.That(File.GetUnixFileMode(folder), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
        Assert.That(Directory.GetFiles(folder), Is.EqualTo(new[] { path }), "no temporary file is left");
    }

    [Test]
    [Platform(Exclude = "Win")]
    [UnsupportedOSPlatform("windows")]
    public void Save_OnUnix_KeepsTheModeOfAnExistingFile()
    {
        string path = Write("{}");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        var file = UserSecretsFile.Load(path);

        file.Set("K", "v");
        file.Save(path);

        Assert.That(File.GetUnixFileMode(path), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead));
    }

    [Test]
    public void Set_KeyExistsFlatWithNestedRest_ReplacesInPlace()
    {
        var file = UserSecretsFile.Load(Write("""{"A:B":{"C":"old"}}"""));

        file.Set("A:B:C", "new");

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["A:B:C"] = "new" }));
    }

    [Test]
    public void Set_FirstCandidateHasNoMatch_BacktracksToTheOtherForm()
    {
        var file = UserSecretsFile.Load(Write("""{"A:B":{"C":"old"},"A":{"Other":"1"}}"""));

        file.Set("A:B:C", "new");

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["A:B:C"] = "new", ["A:Other"] = "1" }));
    }

    [Test]
    public void Remove_MixedKey_RemovesIt()
    {
        var file = UserSecretsFile.Load(Write("""{"A:B":{"C":"1","D":"2"}}"""));

        Assert.That(file.Remove("A:B:C"), Is.True);

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["A:B:D"] = "2" }));
    }

    [Test]
    public void Remove_FlatKey_RemovesIt()
    {
        var file = UserSecretsFile.Load(Write("""{"A:B:C":"1","Mine":"2"}"""));

        Assert.That(file.Remove("a:b:c"), Is.True);

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["Mine"] = "2" }));
    }

    [Test]
    public void Flatten_Arrays_ExpandsElementsByIndex()
    {
        var file = UserSecretsFile.Load(Write("""{"A":{"B":["x","y"]}}"""));

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["A:B:0"] = "x", ["A:B:1"] = "y" }));
    }

    [Test]
    public void Set_And_Remove_KeyIsAnArrayElement_ThrowWithoutRevealingTheValue()
    {
        var file = UserSecretsFile.Load(Write("""{"A":{"B":["x"]}}"""));

        CliException set = Assert.Throws<CliException>(() => file.Set("A:B:0", "secret-value"))!;
        CliException remove = Assert.Throws<CliException>(() => file.Remove("A:B:0"))!;

        Assert.That(set.Message, Does.Contain("A:B:0").And.Not.Contain("secret-value"));
        Assert.That(remove.Message, Does.Contain("A:B:0"));
        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["A:B:0"] = "x" }));
    }

    [Test]
    public void Set_KeyStartingWithTheNameOfAnObject_AddsItsOwnKey()
    {
        var file = UserSecretsFile.Load(Write("""{"A":{"B":"1"}}"""));

        file.Set("AXB", "2");

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["A:B"] = "1", ["AXB"] = "2" }));
    }

    [Test]
    public void Set_KeyIsAPropertyOfAnArrayElement_Throws()
    {
        var file = UserSecretsFile.Load(Write("""{"A":[{"C":"x"}]}"""));

        Assert.Throws<CliException>(() => file.Set("A:0:C", "v"));
    }

    [Test]
    public void Set_KeyOnlyStartsWithAPropertyOfAnArrayElement_AddsItFlat()
    {
        var file = UserSecretsFile.Load(Write("""{"A":[{"C":{"D":"x"}}]}"""));

        file.Set("A:0:CXD", "v");

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["A:0:C:D"] = "x", ["A:0:CXD"] = "v" }));
    }

    [Test]
    public void Flatten_NullValue_IsEmpty()
    {
        var file = UserSecretsFile.Load(Write("""{"A":null}"""));

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["A"] = "" }));
    }

    [Test]
    public void Set_IndexBeyondTheArray_AddsFlatWithoutDuplicate()
    {
        var file = UserSecretsFile.Load(Write("""{"A":{"B":["x"]}}"""));

        file.Set("A:B:5", "v");

        Assert.That(file.Flatten(), Is.EqualTo(new Dictionary<string, string> { ["A:B:0"] = "x", ["A:B:5"] = "v" }));
    }

    private string Write(string content)
    {
        string path = Path.Combine(_directory, "secrets.json");
        File.WriteAllText(path, content);
        return path;
    }
}
