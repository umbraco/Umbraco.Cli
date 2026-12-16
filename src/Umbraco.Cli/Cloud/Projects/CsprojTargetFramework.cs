using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Umbraco.Cli.Cloud.Projects;

/// <summary>
/// Reads the .NET major version a project file targets.
/// </summary>
internal static partial class CsprojTargetFramework
{
    /// <summary>
    /// The major version of the project's <c>TargetFramework</c> (<c>net10.0</c> → 10), or the highest of its <c>TargetFrameworks</c>. Returns <see langword="null" /> when the project file
    /// sets neither (such as when <c>Directory.Build.props</c> does), when they aren't <c>netN.M</c>, or when the file can't be read.
    /// </summary>
    public static int? ReadMajor(string csprojPath)
    {
        XDocument document;
        try
        {
            document = CsprojUserSecretsId.Parse(File.ReadAllText(csprojPath), LoadOptions.None);
        }
        catch (Exception exception) when (exception is XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }

        IEnumerable<string> frameworks = document.Descendants()
            .Where(element => element.Name.LocalName is "TargetFramework" or "TargetFrameworks" && element.Parent?.Name.LocalName == "PropertyGroup")
            .SelectMany(element => element.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        int? major = null;
        foreach (string framework in frameworks)
        {
            if (NetFramework().Match(framework) is { Success: true } match && int.TryParse(match.Groups[1].ValueSpan, out int value))
            {
                major = Math.Max(major ?? value, value);
            }
        }

        return major;
    }

    [GeneratedRegex(@"^net(\d+)\.\d+$")]
    private static partial Regex NetFramework();
}
