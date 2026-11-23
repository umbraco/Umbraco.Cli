using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Umbraco.Cli.Tests.TestHelpers;

/// <summary>
/// A request received by <see cref="FakeHttpMessageHandler" />.
/// </summary>
internal sealed partial record RecordedRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, string? ContentType, byte[] Body)
{
    public string BodyText => Encoding.UTF8.GetString(Body);

    /// <summary>
    /// Gets the parts of a <c>multipart/form-data</c> body as text by their name, so tests can assert each value with its name.
    /// </summary>
    public IReadOnlyDictionary<string, string> FormFields()
    {
        string body = BodyText;

        // ContentType holds only the media type, so the boundary is read from the body's first line ("--{boundary}")
        string delimiter = body[..body.IndexOf("\r\n", StringComparison.Ordinal)];
        var fields = new Dictionary<string, string>();
        foreach (string part in body.Split(delimiter))
        {
            int headersEnd = part.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (headersEnd < 0)
            {
                continue; // the text before the first delimiter, and the closing "--"
            }

            Match name = PartNamePattern().Match(part[..headersEnd]);
            if (name.Success is false)
            {
                throw new FormatException($"A multipart part has no Content-Disposition name: {part}");
            }

            string value = part[(headersEnd + 4)..];
            fields.Add(name.Groups["name"].Value, value.EndsWith("\r\n", StringComparison.Ordinal) ? value[..^2] : value);
        }

        return fields;
    }

    [GeneratedRegex("""^Content-Disposition:.*?;\s*name="?(?<name>[^";\r\n]+)"?""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex PartNamePattern();
}
