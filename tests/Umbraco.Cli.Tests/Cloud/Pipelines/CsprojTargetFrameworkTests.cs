using NUnit.Framework;
using Umbraco.Cli.Cloud.Projects;

namespace Umbraco.Cli.Tests.Cloud.Pipelines;

[TestFixture]
public class CsprojTargetFrameworkTests
{
    private string _path = null!;

    [SetUp]
    public void SetUp() => _path = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}.csproj");

    [TearDown]
    public void TearDown() => File.Delete(_path);

    [TestCase("<TargetFramework>net10.0</TargetFramework>", 10)]
    [TestCase("<TargetFramework>net11.0</TargetFramework>", 11)]
    [TestCase("<TargetFrameworks>net9.0;net10.0</TargetFrameworks>", 10)]
    [TestCase("<TargetFramework> net10.0 </TargetFramework>", 10)]
    public void ReadMajor_ReadsTheTargetFramework(string property, int expected)
    {
        File.WriteAllText(_path, $"<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup>{property}</PropertyGroup></Project>");

        Assert.That(CsprojTargetFramework.ReadMajor(_path), Is.EqualTo(expected));
    }

    [Test]
    public void ReadMajor_NoProperty_IsNull()
    {
        // The target framework can be set in Directory.Build.props instead
        File.WriteAllText(_path, "<Project Sdk=\"Microsoft.NET.Sdk.Web\"><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>");

        Assert.That(CsprojTargetFramework.ReadMajor(_path), Is.Null);
    }

    [TestCase("<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework>")]
    [TestCase("<Project><PropertyGroup><TargetFramework>netstandard2.0</TargetFramework></PropertyGroup></Project>")]
    [TestCase("<!DOCTYPE Project [<!ENTITY tf \"net10.0\">]><Project><PropertyGroup><TargetFramework>&tf;</TargetFramework></PropertyGroup></Project>")]
    public void ReadMajor_UnreadableOrUnknown_IsNull(string text)
    {
        File.WriteAllText(_path, text);

        Assert.That(CsprojTargetFramework.ReadMajor(_path), Is.Null);
    }
}
