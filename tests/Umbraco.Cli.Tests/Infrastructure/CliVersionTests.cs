using System.Reflection;
using NUnit.Framework;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
public class CliVersionTests
{
    [Test]
    public void Current_IsTheNuGetPackageVersion()
    {
        // A pre-release package is named 0.2.1-alpha.26.g1a2b3c4, not 0.2.1-alpha.26 as the informational version (0.2.1-alpha.26+1a2b3c4) suggests,
        // so the version comes from the package version the build records
        Assembly assembly = typeof(CliVersion).Assembly;
        string? packageVersion = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(attribute => attribute.Key == "PackageVersion")?.Value;

        Assert.That(packageVersion, Is.Not.Null.And.Not.Empty);
        Assert.That(CliVersion.Current.PackageVersion, Is.EqualTo(packageVersion));
        Assert.That(packageVersion, Does.Not.Contain('+'));
        // Only the major.minor.patch is shared by every build: a build of a release branch between two releases is packaged as 0.2.1-g1a2b3c4,
        // while its informational version is 0.2.1.1+1a2b3c4
        Assert.That(packageVersion, Does.StartWith(assembly.GetName().Version!.ToString(3)));
    }
}
