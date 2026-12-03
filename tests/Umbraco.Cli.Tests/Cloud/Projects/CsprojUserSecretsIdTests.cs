using System.Text;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.Cloud.Projects;

[TestFixture]
internal sealed class CsprojUserSecretsIdTests
{
    private const string Id = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";

    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_directory, recursive: true);

    [Test]
    public void Read_NoId_ReturnsNull()
    {
        string path = Write("<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n");

        Assert.That(CsprojUserSecretsId.Read(path), Is.Null);
    }

    [Test]
    public void Read_IdInSecondPropertyGroup_ReturnsTrimmedId()
    {
        string path = Write("<Project>\n  <PropertyGroup />\n  <PropertyGroup Condition=\"true\">\n    <UserSecretsId> abc </UserSecretsId>\n  </PropertyGroup>\n</Project>\n");

        Assert.That(CsprojUserSecretsId.Read(path), Is.EqualTo("abc"));
    }

    [Test]
    public void ProjectIdOf_UppercaseGuid_Normalizes()
        => Assert.That(CsprojUserSecretsId.ProjectIdOf("Umbraco-Cloud-3F2504E0-4F89-11D3-9A0C-0305E82C3301"), Is.EqualTo(Id));

    [Test]
    public void ProjectIdOf_RandomGuid_ReturnsNull()
        => Assert.That(CsprojUserSecretsId.ProjectIdOf(Guid.NewGuid().ToString()), Is.Null);

    [Test]
    public void ProjectIdOf_MalformedOrMissing_ReturnsNull()
    {
        Assert.That(CsprojUserSecretsId.ProjectIdOf("umbraco-cloud-nope"), Is.Null);
        Assert.That(CsprojUserSecretsId.ProjectIdOf(null), Is.Null);
    }

    [Test]
    public void FixedIdFor_NormalizesTheProjectId()
        => Assert.That(CsprojUserSecretsId.FixedIdFor(Id.ToUpperInvariant()), Is.EqualTo($"umbraco-cloud-{Id}"));

    [Test]
    public void Ensure_NoId_AddsToFirstUnconditionedPropertyGroup()
    {
        const string before = "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\r\n\r\n  <PropertyGroup Condition=\"true\">\r\n    <DebugType>full</DebugType>\r\n  </PropertyGroup>\r\n\r\n  <PropertyGroup>\r\n    <TargetFramework>net10.0</TargetFramework>\r\n    <Nullable>enable</Nullable>\r\n  </PropertyGroup>\r\n\r\n</Project>\r\n";
        string path = Write(before, bom: true);

        CsprojUserSecretsId.EnsureResult result = CsprojUserSecretsId.Ensure(path, Id.ToUpperInvariant());

        Assert.That(result, Is.EqualTo(new CsprojUserSecretsId.EnsureResult($"umbraco-cloud-{Id}", true, null)));
        string line = $"    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\r\n";
        byte[] bytes = File.ReadAllBytes(path);
        Assert.That(bytes.Take(3), Is.EqualTo(new byte[] { 0xEF, 0xBB, 0xBF }));
        Assert.That(Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), Is.EqualTo(before.Replace("  <PropertyGroup>\r\n", "  <PropertyGroup>\r\n" + line)));
        Assert.That(CsprojUserSecretsId.Read(path), Is.EqualTo($"umbraco-cloud-{Id}"));
    }

    [Test]
    public void Ensure_ProjectFileOnOneLine_AddsOnlyTheElement()
    {
        const string before = "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";
        string path = Write(before);

        CsprojUserSecretsId.Ensure(path, Id);

        // Line breaks aside, nothing but the element is added (no indentation is taken from text before the tag)
        string after = File.ReadAllText(path).Replace("\r", "").Replace("\n", "");
        Assert.That(after, Is.EqualTo(before.Replace("<PropertyGroup>", $"<PropertyGroup><UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>")));
    }

    [Test]
    public void Ensure_NoPropertyGroupWithoutCondition_AddsOneAfterTheLast()
    {
        string path = Write("<Project>\n  <PropertyGroup Condition=\"true\">\n    <A>1</A>\n  </PropertyGroup>\n  <ItemGroup />\n</Project>\n");

        CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project>\n  <PropertyGroup Condition=\"true\">\n    <A>1</A>\n  </PropertyGroup>\n  <PropertyGroup>\n    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\n  </PropertyGroup>\n  <ItemGroup />\n</Project>\n"));
    }

    [Test]
    public void Ensure_EmptyPropertyGroup_FillsIt()
    {
        string path = Write("<Project>\n  <PropertyGroup />\n</Project>\n");

        CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project>\n  <PropertyGroup>\n    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\n  </PropertyGroup>\n</Project>\n"));
    }

    [Test]
    public void Ensure_SameProjectDifferentCase_IsUnchanged()
    {
        string content = $"<Project>\n  <PropertyGroup>\n    <UserSecretsId>Umbraco-Cloud-{Id.ToUpperInvariant()}</UserSecretsId>\n  </PropertyGroup>\n</Project>";
        string path = Write(content);
        byte[] before = File.ReadAllBytes(path);

        CsprojUserSecretsId.EnsureResult result = CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(result.Changed, Is.False);
        Assert.That(result.UserSecretsId, Is.EqualTo($"Umbraco-Cloud-{Id.ToUpperInvariant()}"));
        Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
    }

    [Test]
    public void Ensure_OtherId_ReplacesAndReturnsPrevious()
    {
        string path = Write("<Project>\r\n  <PropertyGroup>\r\n    <!-- keep -->\r\n    <UserSecretsId>some-random-id</UserSecretsId>\r\n    <A>1</A>\r\n  </PropertyGroup>\r\n</Project>\r\n");

        CsprojUserSecretsId.EnsureResult result = CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(result, Is.EqualTo(new CsprojUserSecretsId.EnsureResult($"umbraco-cloud-{Id}", true, "some-random-id")));
        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project>\r\n  <PropertyGroup>\r\n    <!-- keep -->\r\n    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\r\n    <A>1</A>\r\n  </PropertyGroup>\r\n</Project>\r\n"));
    }

    [Test]
    public void Ensure_SelfClosingElement_BecomesAnElementWithTheId()
    {
        string path = Write("<Project>\n  <PropertyGroup>\n    <UserSecretsId />\n    <A>1</A>\n  </PropertyGroup>\n</Project>\n");

        CsprojUserSecretsId.EnsureResult result = CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(result, Is.EqualTo(new CsprojUserSecretsId.EnsureResult($"umbraco-cloud-{Id}", true, "")));
        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project>\n  <PropertyGroup>\n    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\n    <A>1</A>\n  </PropertyGroup>\n</Project>\n"));
    }

    [Test]
    public void Ensure_ElementWithAttributes_ReplacesTheValueAndKeepsTheAttribute()
    {
        string path = Write("<Project>\n  <PropertyGroup>\n    <UserSecretsId Label=\"a>b\">old</UserSecretsId>\n  </PropertyGroup>\n</Project>\n");

        CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project>\n  <PropertyGroup>\n    <UserSecretsId Label=\"a>b\">umbraco-cloud-{Id}</UserSecretsId>\n  </PropertyGroup>\n</Project>\n"));
    }

    [Test]
    public void Ensure_CommentInsideTheElement_ReplacesTheWholeValue()
    {
        string path = Write("<Project>\n  <PropertyGroup>\n    <UserSecretsId><!-- team id -->abc</UserSecretsId>\n  </PropertyGroup>\n</Project>\n");

        CsprojUserSecretsId.EnsureResult result = CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(result.PreviousId, Is.EqualTo("abc"));
        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project>\n  <PropertyGroup>\n    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\n  </PropertyGroup>\n</Project>\n"));
        Assert.That(CsprojUserSecretsId.Read(path), Is.EqualTo($"umbraco-cloud-{Id}"));
    }

    [Test]
    public void Read_SeveralIds_ReturnsTheLastLikeMsBuild()
    {
        string path = Write("<Project>\n  <PropertyGroup>\n    <UserSecretsId>abc</UserSecretsId>\n  </PropertyGroup>\n  <PropertyGroup>\n    <UserSecretsId>def</UserSecretsId>\n  </PropertyGroup>\n</Project>\n");

        Assert.That(CsprojUserSecretsId.Read(path), Is.EqualTo("def"));
    }

    [Test]
    public void Ensure_SeveralIds_ReplacesTheLastLikeMsBuild()
    {
        string path = Write("<Project>\n  <PropertyGroup>\n    <UserSecretsId>abc</UserSecretsId>\n  </PropertyGroup>\n  <PropertyGroup>\n    <UserSecretsId>def</UserSecretsId>\n  </PropertyGroup>\n</Project>\n");

        CsprojUserSecretsId.EnsureResult result = CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(result.PreviousId, Is.EqualTo("def"));
        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project>\n  <PropertyGroup>\n    <UserSecretsId>abc</UserSecretsId>\n  </PropertyGroup>\n  <PropertyGroup>\n    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\n  </PropertyGroup>\n</Project>\n"));
        Assert.That(CsprojUserSecretsId.Read(path), Is.EqualTo($"umbraco-cloud-{Id}"));
    }

    [Test]
    public void Ensure_PropertyGroupWithGreaterThanInCondition_InsertsInsideIt()
    {
        string path = Write("<Project>\n  <PropertyGroup Label=\"a>b\">\n    <A>1</A>\n  </PropertyGroup>\n</Project>\n");

        CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project>\n  <PropertyGroup Label=\"a>b\">\n    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\n    <A>1</A>\n  </PropertyGroup>\n</Project>\n"));
    }

    [Test]
    public void Ensure_IdOnlyInAComment_IgnoresItAndLeavesTheCommentUntouched()
    {
        const string comment = "<!-- <UserSecretsId>umbraco-cloud-8f2504e0-4f89-11d3-9a0c-0305e82c3302</UserSecretsId> -->";
        string path = Write($"<Project>\n  {comment}\n  <PropertyGroup>\n    <A>1</A>\n  </PropertyGroup>\n</Project>\n");
        Assert.That(CsprojUserSecretsId.Read(path), Is.Null);

        CsprojUserSecretsId.EnsureResult result = CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(result.PreviousId, Is.Null);
        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project>\n  {comment}\n  <PropertyGroup>\n    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\n    <A>1</A>\n  </PropertyGroup>\n</Project>\n"));
    }

    [Test]
    public void Ensure_NoPropertyGroup_CreatesOneAndStaysValidXml()
    {
        string path = Write("<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <ItemGroup />\n</Project>\n");

        CsprojUserSecretsId.Ensure(path, Id);

        Assert.That(CsprojUserSecretsId.Read(path), Is.EqualTo($"umbraco-cloud-{Id}"));
        Assert.That(File.ReadAllText(path), Is.EqualTo($"<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <ItemGroup />\n  <PropertyGroup>\n    <UserSecretsId>umbraco-cloud-{Id}</UserSecretsId>\n  </PropertyGroup>\n</Project>\n"));
    }

    [Test]
    public void Read_ProjectWithDoctype_ThrowsXmlException()
    {
        string path = Write("<!DOCTYPE Project [<!ENTITY x \"y\">]>\n<Project><PropertyGroup><UserSecretsId>&x;</UserSecretsId></PropertyGroup></Project>\n");

        Assert.Throws<System.Xml.XmlException>(() => CsprojUserSecretsId.Read(path));
        Assert.Throws<System.Xml.XmlException>(() => CsprojUserSecretsId.Ensure(path, Id));
    }

    [Test]
    public void Ensure_ProjectFileIsASymbolicLink_ThrowsUsageExceptionAndLeavesTheTarget()
    {
        const string content = "<Project>\n  <PropertyGroup />\n</Project>\n";
        string target = Write(content);
        string link = Path.Combine(_directory, "Link.csproj");
        WebProjectLocatorTests.AssumeSymbolicLink(link, target);

        UsageException exception = Assert.Throws<UsageException>(() => CsprojUserSecretsId.Ensure(link, Id))!;

        Assert.That(exception.Message, Does.Contain(link));
        Assert.That(File.ReadAllText(target), Is.EqualTo(content));
    }

    private string Write(string content, bool bom = false)
    {
        string path = Path.Combine(_directory, "Web.csproj");
        File.WriteAllBytes(path, [.. (bom ? Encoding.UTF8.GetPreamble() : []), .. Encoding.UTF8.GetBytes(content)]);
        return path;
    }
}
