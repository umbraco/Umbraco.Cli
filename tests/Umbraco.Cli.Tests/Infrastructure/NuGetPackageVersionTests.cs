using NuGet.Versioning;
using NUnit.Framework;
using Umbraco.Cli.Infrastructure.NuGet;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
internal sealed class NuGetPackageVersionTests
{
    [Test]
    public void GetDependencies_FrameworkIndependentGroup_IsUsed()
    {
        NuGetPackageVersion version = Version(("any", "Umbraco.Cms.Core"));

        Assert.That(version.GetDependencies().Select(dependency => dependency.Id), Is.EqualTo(new[] { "Umbraco.Cms.Core" }));
    }

    [Test]
    public void GetDependencies_LongFormNetCoreAppGroup_WinsOverNetStandard()
    {
        NuGetPackageVersion version = Version((".NETStandard2.0", "Standard"), (".NETCoreApp10.0", "Core"));

        Assert.That(version.GetDependencies().Select(dependency => dependency.Id), Is.EqualTo(new[] { "Core" }));
    }

    private static NuGetPackageVersion Version(params (string Framework, string DependencyId)[] groups)
        => new(
            "Umbraco.Forms",
            NuGetVersion.Parse("17.0.0"),
            Listed: true,
            Published: null,
            [.. groups.Select(group => new NuGetDependencyGroup(group.Framework, [new NuGetDependency(group.DependencyId, VersionRange.Parse("[17.0.0, )"))]))]);
}
