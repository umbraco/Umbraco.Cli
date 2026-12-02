using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;
using NUnit.Framework;
using Umbraco.Cli.Cloud.Api;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.NuGet;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;
using Umbraco.Cli.Tests.Deploy;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.Cloud;

/// <summary>
/// The shared fixture of the commands that make an Umbraco project ready for Umbraco Cloud: a temporary directory, a fake dotnet CLI and fake NuGet and Cloud API clients.
/// </summary>
internal abstract class CloudProjectCommandTestBase
{
    protected static readonly DateTimeOffset Now = new(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The project file of a created or existing Umbraco project, shaped like the template's.
    /// </summary>
    protected const string ProjectFile = "<Project Sdk=\"Microsoft.NET.Sdk.Web\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n";

    /// <summary>
    /// Gets the path of the user secrets file of <paramref name="userSecretsId" /> in the test's profile.
    /// </summary>
    protected string SecretsPath(string userSecretsId) => Path.Combine(_environment.Variables["APPDATA"], "Microsoft", "UserSecrets", userSecretsId, "secrets.json");

    internal string _directory = null!;
    internal FakeEnvironment _environment = null!;
    internal Mock<IDotnetCli> _dotnet = null!;
    internal Mock<IPrompter> _prompter = null!;
    internal List<string[]> _commands = null!;
    internal FakeNuGetClient _nuGet = null!;
    internal Mock<ICloudApiClient> _cloudApi = null!;
    internal Mock<IGit> _git = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        _environment = new FakeEnvironment(_directory)
        {
            CacheDirectory = Path.Combine(_directory, ".cache"),
            DataDirectory = Path.Combine(_directory, ".data"),
        };
        _environment.Variables["APPDATA"] = Path.Combine(_directory, ".appdata");
        _commands = [];
        _prompter = new Mock<IPrompter>(MockBehavior.Strict);
        _cloudApi = new Mock<ICloudApiClient>(MockBehavior.Strict);
        _git = new Mock<IGit>();
        _dotnet = new Mock<IDotnetCli>();
        _dotnet.Setup(x => x.GetSdkVersionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync("10.0.401");
        _dotnet
            .Setup(x => x.RunAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<IReadOnlyList<string>, string, CancellationToken>((arguments, _, _) => Simulate(arguments))
            .ReturnsAsync(new ProcessResult(0, string.Empty, string.Empty));

        _nuGet = new FakeNuGetClient()
            .Add("Umbraco.Cms", "17.0.0", new DateTimeOffset(2025, 11, 27, 0, 0, 0, TimeSpan.Zero))
            .Add("Umbraco.Cms", "18.0.0", new DateTimeOffset(2026, 6, 25, 0, 0, 0, TimeSpan.Zero))
            .Add("Umbraco.Templates", "17.7.0")
            .Add("Umbraco.Templates", "18.2.0")
            .Add("Umbraco.Templates", "18.3.0-rc")
            .Add("Umbraco.Cloud.Cms", "17.2.3", dependencies: "Umbraco.Cms.Core [17.0.0, 18.0.0)")
            .Add("Umbraco.Cloud.Cms", "18.0.3", dependencies: "Umbraco.Cms.Core [18.0.0, 19.0.0)")
            .Add("Umbraco.Cloud.StorageProviders.AzureBlob", "17.1.0")
            .Add("Umbraco.Cloud.StorageProviders.AzureBlob", "18.0.0")
            .Add("Umbraco.Deploy.Cloud", "17.3.1")
            .Add("Umbraco.Deploy.Cloud", "18.1.1")
            .Add("Umbraco.Deploy.OnPrem", "17.3.1")
            .Add("Umbraco.Deploy.OnPrem", "18.1.1")
            .Add("Umbraco.Forms", "17.5.2")
            .Add("Umbraco.Forms", "18.1.3")
            .Add("Umbraco.Forms.Deploy", "17.0.1")
            .Add("Umbraco.Forms.Deploy", "18.0.1");
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_directory, recursive: true);

    protected string CreateExistingProject(params (string Id, string Version)[] packages) => CreateExistingProject(null, packages);

    /// <summary>
    /// Creates (or re-sets up) an existing Umbraco project that references the packages, in a subdirectory of the temporary directory when given; an existing <c>appsettings.json</c> is kept.
    /// </summary>
    protected string CreateExistingProject(string? subdirectory, params (string Id, string Version)[] packages)
    {
        string directory = subdirectory is null ? _directory : Path.Combine(_directory, subdirectory);
        Directory.CreateDirectory(directory);
        string project = Path.Combine(directory, "Site.csproj");
        File.WriteAllText(project, ProjectFile);
        string appSettings = Path.Combine(directory, "appsettings.json");
        if (File.Exists(appSettings) is false)
        {
            File.WriteAllText(appSettings, "{}");
        }

        _dotnet
            .Setup(x => x.ListPackagesAsync(project, It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DeployPackageDetectorTests.PackageList(
                topLevel: packages,
                transitive: packages.Where(package => package.Id == "Umbraco.Cms").Select(package => ("Umbraco.Cms.Core", package.Version)).ToArray()));
        return project;
    }

    /// <summary>
    /// Simulates the files the real dotnet commands create.
    /// </summary>
    protected void Simulate(IReadOnlyList<string> arguments)
    {
        _commands.Add([.. arguments]);
        if (arguments is ["new", "umbraco", "-n", string name, "-o", string output, ..])
        {
            Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output, $"{name}.csproj"), ProjectFile);
            File.WriteAllText(Path.Combine(output, "Directory.Packages.props"), "<Project />");
            File.WriteAllText(Path.Combine(output, "appsettings.json"), "{\n  \"Umbraco\": {}\n}");
        }
        else if (arguments is ["new", "gitignore", "-o", string gitignoreRoot])
        {
            File.WriteAllText(Path.Combine(gitignoreRoot, ".gitignore"), "[Bb]in/\n");
        }
        else if (arguments is ["new", "sln", "-n", string solution, "-o", string root, ..])
        {
            File.WriteAllText(Path.Combine(root, $"{solution}.slnx"), "<Solution>\n</Solution>\n");
        }
    }

    /// <summary>
    /// Adds commands that are not registered in the CLI to the root command of the runs; none by default.
    /// </summary>
    protected virtual Action<Command, Func<IServiceProvider>>? ExtendRootCommand => null;

    protected Task<CliResult> RunAsync(params string[] args) => RunAsync(new FakeTimeProvider(Now), args);

    protected Task<CliResult> RunAsync(TimeProvider timeProvider, params string[] args)
        => CliRunner.RunAsync(
            _environment,
            services =>
            {
                services.AddSingleton(_dotnet.Object);
                services.AddSingleton(_prompter.Object);
                services.AddSingleton<INuGetClient>(_nuGet);
                services.AddSingleton(_cloudApi.Object);
                services.AddSingleton(_git.Object);
                services.AddSingleton(timeProvider);
            },
            ExtendRootCommand,
            args);
}
