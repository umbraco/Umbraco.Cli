using System.Text.Json.Nodes;
using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Cloud.Projects;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Tests.TestHelpers;

namespace Umbraco.Cli.Tests.New;

/// <summary>
/// Creates a real Umbraco project: installs Umbraco.Templates into a temporary template store, queries nuget.org, restores and builds (needs network access).
/// </summary>
[TestFixture]
[Category("Integration")]
public class NewIntegrationTests
{
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Build servers may still hold files open; the temporary directory is cleaned up by the OS
        }
    }

    [Test]
    public async Task New_CreatesAnUmbracoProjectThatBuilds()
    {
        var environment = new FakeEnvironment(_directory)
        {
            CacheDirectory = Path.Combine(_directory, ".cache"),
            DataDirectory = Path.Combine(_directory, ".data"),
        };
        environment.Variables["APPDATA"] = Path.Combine(_directory, ".appdata");
        environment.Variables["HOME"] = Path.Combine(_directory, ".home");
        environment.Variables[CloudCredentialsResolver.ProjectIdVariable] = "00000000-0000-0000-0000-000000000001";

        CliResult result = await CliRunner.RunAsync(environment, null, "new", "--name", "MySite", "--cloud", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["cloud"]!.GetValue<bool>(), Is.True);
        Assert.That(json["built"]!.GetValue<bool>(), Is.True);
        Assert.That(json["packages"]!.AsArray().Select(package => package!["action"]!.GetValue<string>()), Is.All.EqualTo("added"));
        Assert.That(json["packages"]!.AsArray().Select(package => package!["id"]!.GetValue<string>()), Does.Contain("Umbraco.Forms").And.Contain("Umbraco.Forms.Deploy"));
        string project = Path.Combine(_directory, "src", "MySite", "MySite.csproj");
        Assert.That(File.Exists(project), Is.True);
        Assert.That(File.Exists(Path.Combine(_directory, "MySite.slnx")), Is.True);

        // The template's project file gets the fixed UserSecretsId, and still builds with it
        Assert.That(CsprojUserSecretsId.Read(project), Is.EqualTo("umbraco-cloud-00000000-0000-0000-0000-000000000001"));
        Assert.That(json["csprojUpdated"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task New_WithoutCloud_CreatesAnUmbracoProjectThatBuilds()
    {
        var environment = new FakeEnvironment(_directory)
        {
            CacheDirectory = Path.Combine(_directory, ".cache"),
            DataDirectory = Path.Combine(_directory, ".data"),
        };
        environment.Variables["APPDATA"] = Path.Combine(_directory, ".appdata");
        environment.Variables["HOME"] = Path.Combine(_directory, ".home");

        CliResult result = await CliRunner.RunAsync(environment, null, "new", "--name", "MySite", "--cloud", "false", "--add", "deploy", "--add", "forms", "-o", "json");

        Assert.That(result.ExitCode, Is.EqualTo(ExitCodes.Success), result.ToString());
        JsonNode json = JsonNode.Parse(result.Stdout)!;
        Assert.That(json["cloud"]!.GetValue<bool>(), Is.False);
        Assert.That(json["built"]!.GetValue<bool>(), Is.True);
        Assert.That(json["packages"]!.AsArray().Select(package => $"{package!["id"]} {package["action"]}"), Is.EqualTo(new[] { "Umbraco.Deploy.OnPrem added", "Umbraco.Forms added", "Umbraco.Forms.Deploy added" }));
        Assert.That(File.Exists(Path.Combine(_directory, "src", "MySite", "MySite.csproj")), Is.True);
        Assert.That(File.Exists(Path.Combine(_directory, "MySite.slnx")), Is.True);
    }
}
