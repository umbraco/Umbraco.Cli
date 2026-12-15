using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace Umbraco.Cli.Tests.TestHelpers;

/// <summary>
/// Compares generated text with a reviewed copy in the <c>Expected</c> folder next to the test file.
/// Run the tests with <c>UMBRACO_CLI_UPDATE_EXPECTED=1</c> to write the copies after a deliberate change, then review the diff.
/// </summary>
internal static class ExpectedFile
{
    public const string UpdateVariable = "UMBRACO_CLI_UPDATE_EXPECTED";

    public static void AssertMatches(string actual, string name, [CallerFilePath] string callerFile = "")
    {
        string path = Path.Combine(Path.GetDirectoryName(callerFile)!, "Expected", name);
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            return;
        }

        Assert.That(File.Exists(path), Is.True, $"{path} doesn't exist. Run the tests with {UpdateVariable}=1 to write it, then review it.");

        // Git may check the copy out with CRLF line endings
        string expected = File.ReadAllText(path).ReplaceLineEndings("\n");
        Assert.That(actual, Is.EqualTo(expected), $"The output differs from {path}. If the change is deliberate, run the tests with {UpdateVariable}=1 and review the diff.");
    }
}
