namespace Umbraco.Cli.Cloud.Pipelines;

/// <summary>
/// Everything a pipeline file is written from.
/// </summary>
/// <param name="Plan">The project and the Environments the pipeline deploys to.</param>
/// <param name="ProjectPath">The web project to publish, relative to the repository root, with <c>/</c> separators.</param>
/// <param name="Branch">The branch whose pushes run the pipeline: the repository's default branch.</param>
/// <param name="Dotnet">The .NET SDK the pipeline installs.</param>
/// <param name="CliVersion">The version of the Umbraco CLI the pipeline installs: the one that writes the file.</param>
/// <param name="WrittenOn">The date in the file's header comment.</param>
internal sealed record PipelineFileInput(PipelinePlan Plan, string ProjectPath, string Branch, DotnetSdk Dotnet, string CliVersion, DateOnly WrittenOn);

/// <summary>
/// The .NET SDK a pipeline installs.
/// </summary>
/// <param name="UseGlobalJson">Whether the build job also installs the SDK the repository's <c>global.json</c> pins.</param>
/// <param name="Version">The SDK version to install, such as <c>10.0.x</c>: the project's target framework, and at least .NET 10, which the Umbraco CLI needs.</param>
internal sealed record DotnetSdk(bool UseGlobalJson, string Version);
