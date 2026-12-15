namespace Umbraco.Cli.Infrastructure;

/// <summary>
/// The version of the running CLI, as a NuGet package version.
/// </summary>
/// <param name="PackageVersion">The informational version without its <c>+commit</c> build metadata, such as <c>0.3.0</c> or <c>0.2.1-alpha.18</c>.</param>
/// <param name="IsPublicRelease">
/// Whether this is a public release: one built from a <c>release-*</c> tag, which is what the release pipeline pushes to nuget.org. Other builds (pull requests and
/// <c>develop</c>) only go to the pre-release feed, so a pipeline can't install them from nuget.org.
/// </param>
internal sealed record CliVersion(string PackageVersion, bool IsPublicRelease)
{
    public static CliVersion Current { get; } = new(ThisAssembly.AssemblyInformationalVersion.Split('+')[0], ThisAssembly.IsPublicRelease);
}
