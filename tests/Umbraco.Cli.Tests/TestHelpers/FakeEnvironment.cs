using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.TestHelpers;

/// <summary>
/// A non-interactive environment with controllable variables (redirected stdin and stderr, like CI).
/// </summary>
internal sealed class FakeEnvironment : IEnvironment
{
    public FakeEnvironment(string? currentDirectory = null)
    {
        CurrentDirectory = currentDirectory ?? Path.GetTempPath();

        // Default the profile locations into a per-instance temporary directory, so no test reads or writes the real profile.
        string profile = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-profile-{Guid.NewGuid():N}");
        Variables["APPDATA"] = profile;
        Variables["HOME"] = profile;
        DataDirectory = Path.Combine(profile, "data");
    }

    public Dictionary<string, string> Variables { get; } = new(StringComparer.Ordinal);

    public string CurrentDirectory { get; set; }

    public string CacheDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "umbraco-cli-tests-cache");

    public string DataDirectory { get; set; }

    public bool IsInputRedirected { get; set; } = true;

    public bool IsErrorRedirected { get; set; } = true;

    public string? GetVariable(string name) => Variables.TryGetValue(name, out string? value) ? value : null;
}
