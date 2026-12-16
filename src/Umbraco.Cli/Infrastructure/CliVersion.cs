using System.Reflection;

namespace Umbraco.Cli.Infrastructure;

/// <summary>
/// The version of the running CLI, as a NuGet package version.
/// </summary>
/// <param name="PackageVersion">
/// The version of the package the CLI was installed from, as the build records it, such as <c>0.3.0</c> or <c>0.2.1-alpha.26.g1a2b3c4</c>. A pre-release package isn't named after
/// the informational version (<c>0.2.1-alpha.26+1a2b3c4</c>).
/// </param>
/// <param name="IsPublicRelease">
/// Whether this is a public release: one built from a <c>release-*</c> tag, which is what the release pipeline pushes to nuget.org. Other builds (pull requests and
/// <c>develop</c>) only go to the pre-release feed, so a pipeline can't install them from nuget.org.
/// </param>
internal sealed record CliVersion(string PackageVersion, bool IsPublicRelease)
{
    public static CliVersion Current { get; } = new(ReadPackageVersion(), ThisAssembly.IsPublicRelease);

    /// <summary>
    /// The <c>PackageVersion</c> the build records (see <c>AddPackageVersionMetadata</c> in the project file), else the informational version without its build metadata.
    /// </summary>
    private static string ReadPackageVersion()
        => typeof(CliVersion).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(attribute => attribute.Key == "PackageVersion")?.Value is { Length: > 0 } version
            ? version
            : ThisAssembly.AssemblyInformationalVersion.Split('+')[0];
}
