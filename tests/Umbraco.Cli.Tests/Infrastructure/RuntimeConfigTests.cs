using System.Text.Json;
using NUnit.Framework;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
internal sealed class RuntimeConfigTests
{
    [Test]
    public void RuntimeConfig_RollsForwardToANewerMajor()
    {
        // The build copies the referenced tool's runtimeconfig.json next to the tests
        string path = Path.Combine(AppContext.BaseDirectory, "Umbraco.Cli.runtimeconfig.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));

        // The tool targets the LTS release, but must start where only a newer major runtime is installed (RollForward in Umbraco.Cli.csproj)
        string? rollForward = document.RootElement.GetProperty("runtimeOptions").GetProperty("rollForward").GetString();

        Assert.That(rollForward, Is.EqualTo("Major"));
    }
}
