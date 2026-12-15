using System.Text;
using System.Xml;
using System.Xml.Linq;
using Umbraco.Cli.Cloud.Credentials;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud.Projects;

/// <summary>
/// Reads and sets the <c>UserSecretsId</c> in a project file. A project that uses the fixed ID <c>umbraco-cloud-{projectId}</c> points a repository at its Cloud project.
/// </summary>
internal static class CsprojUserSecretsId
{
    private const string ElementName = "UserSecretsId";
    private const string GroupName = "PropertyGroup";
    private const string FixedIdPrefix = "umbraco-cloud-";

    /// <summary>
    /// The outcome of <see cref="Ensure" />.
    /// </summary>
    /// <param name="UserSecretsId">The <c>UserSecretsId</c> in the file afterwards, as written.</param>
    /// <param name="Changed">Whether the file was written.</param>
    /// <param name="PreviousId">The ID that was replaced, if any.</param>
    internal sealed record EnsureResult(string UserSecretsId, bool Changed, string? PreviousId);

    /// <summary>
    /// Gets the trimmed value of the last <c>UserSecretsId</c> under a <c>PropertyGroup</c> (the one MSBuild uses), or <c>null</c> when there's none.
    /// </summary>
    /// <exception cref="XmlException">The file isn't valid XML.</exception>
    public static string? Read(string csprojPath)
        => FindElement(Parse(File.ReadAllText(csprojPath), LoadOptions.PreserveWhitespace))?.Value.Trim();

    /// <summary>
    /// Gets the normalized project ID when <paramref name="userSecretsId" /> is <c>umbraco-cloud-{guid}</c> (the prefix is matched case-insensitively), else <c>null</c>.
    /// </summary>
    public static string? ProjectIdOf(string? userSecretsId)
        => userSecretsId?.Trim() is { } trimmed
            && trimmed.StartsWith(FixedIdPrefix, StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(trimmed.AsSpan(FixedIdPrefix.Length), out Guid guid)
                ? guid.ToString("D")
                : null;

    /// <summary>
    /// Gets the fixed <c>UserSecretsId</c> for <paramref name="projectId" />.
    /// </summary>
    /// <exception cref="Umbraco.Cli.Infrastructure.UsageException"><paramref name="projectId" /> isn't a GUID.</exception>
    public static string FixedIdFor(string projectId) => FixedIdPrefix + ProjectIds.Normalize(projectId);

    /// <summary>
    /// Makes the project file's <c>UserSecretsId</c> the fixed ID of <paramref name="projectId" />: keeps it when it's already that project's (however it's written), else inserts or replaces it.
    /// Only that element changes; the rest of the file (line endings, BOM, indentation) is kept byte for byte. A project file that is a symbolic link is never written,
    /// as the write would go to the link's target, which a cloned repository could point anywhere.
    /// </summary>
    /// <exception cref="Umbraco.Cli.Infrastructure.UsageException"><paramref name="projectId" /> isn't a GUID, or the project file needs changing and is a symbolic link.</exception>
    public static EnsureResult Ensure(string csprojPath, string projectId)
    {
        string fixedId = FixedIdFor(projectId);
        byte[] bytes = File.ReadAllBytes(csprojPath);
        string text;
        Encoding encoding;
        using (var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true))
        {
            text = reader.ReadToEnd();
            encoding = reader.CurrentEncoding;
        }

        XDocument document = Parse(text, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        XElement? existing = FindElement(document);
        string? previous = existing?.Value.Trim();
        if (existing is not null && ProjectIdOf(previous) == ProjectIds.Normalize(projectId))
        {
            return new EnsureResult(previous!, false, null);
        }

        if (new FileInfo(csprojPath).LinkTarget is not null)
        {
            throw new UsageException(
                $"{csprojPath} is a symbolic link, so the CLI doesn't set its UserSecretsId.",
                $"Add <{ElementName}>{fixedId}</{ElementName}> to the project file yourself.");
        }

        string updated = existing is not null
            ? Replace(text, existing, fixedId)
            : Insert(text, document, fixedId);

        byte[] preamble = bytes.AsSpan().StartsWith(encoding.GetPreamble()) ? encoding.GetPreamble() : [];
        AtomicFile.WriteAllBytes(csprojPath, [.. preamble, .. encoding.GetBytes(updated)]);
        return new EnsureResult(fixedId, true, previous);
    }

    /// <summary>
    /// Gets the last <c>UserSecretsId</c> under a <c>PropertyGroup</c>: MSBuild evaluates them in order, so the last one is the value (conditions aren't evaluated).
    /// </summary>
    private static XElement? FindElement(XDocument document)
        => document.Root?.Elements().Where(IsGroup).SelectMany(group => group.Elements()).LastOrDefault(element => element.Name.LocalName == ElementName);

    private static bool IsGroup(XElement element) => element.Name.LocalName == GroupName;

    private static string Replace(string text, XElement element, string fixedId)
    {
        int start = TagStart(text, element);
        int tagEnd = TagEnd(text, start);
        if (text[tagEnd - 1] == '/')
        {
            // <UserSecretsId /> becomes an element with the ID
            return string.Concat(text[..(tagEnd - 1)].TrimEnd(), ">", fixedId, "</", TagName(text, start), ">", text[(tagEnd + 1)..]);
        }

        // The value is everything up to the closing tag, including a comment or CDATA inside it
        int contentStart = tagEnd + 1;
        int contentEnd = text.IndexOf($"</{TagName(text, start)}", contentStart, StringComparison.Ordinal);
        return string.Concat(text[..contentStart], fixedId, text[contentEnd..]);
    }

    /// <summary>
    /// Gets the element name, as written, of the tag that starts at <paramref name="start" />.
    /// </summary>
    private static string TagName(string text, int start)
    {
        int nameEnd = start + 1;
        while (char.IsWhiteSpace(text[nameEnd]) is false && text[nameEnd] is not ('/' or '>'))
        {
            nameEnd++;
        }

        return text[(start + 1)..nameEnd];
    }

    /// <summary>
    /// Parses project file text, refusing DTDs (the file can come from a cloned repository) and external resolution.
    /// </summary>
    /// <exception cref="XmlException">The text isn't valid XML, or has a DTD.</exception>
    internal static XDocument Parse(string text, LoadOptions options)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader, options);
    }

    /// <summary>
    /// Gets the offset of the <c>&gt;</c> closing the tag that starts at <paramref name="start" />, skipping any inside quoted attribute values.
    /// </summary>
    private static int TagEnd(string text, int start)
    {
        char quote = '\0';
        for (int index = start; index < text.Length; index++)
        {
            char current = text[index];
            if (quote != '\0')
            {
                quote = current == quote ? '\0' : quote;
            }
            else if (current is '"' or '\'')
            {
                quote = current;
            }
            else if (current == '>')
            {
                return index;
            }
        }

        throw new XmlException("The project file has an unterminated tag.");
    }

    private static string Insert(string text, XDocument document, string fixedId)
    {
        string eol = text.Contains("\r\n") ? "\r\n" : text.Contains('\n') ? "\n" : "\r\n";
        XElement root = document.Root!;
        List<XElement> groups = root.Elements().Where(IsGroup).ToList();
        XElement? target = groups.FirstOrDefault(group => group.Attribute("Condition") is null);
        string element = $"<{ElementName}>{fixedId}</{ElementName}>";

        if (target is null)
        {
            // No group to add to: add a new one after the last group, else before the closing tag of the project
            string groupIndent = groups.Count > 0 ? IndentOf(text, TagStart(text, groups[^1])) : "  ";
            string block = $"<{GroupName}>{eol}{groupIndent}  {element}{eol}{groupIndent}</{GroupName}>";
            if (groups.Count > 0)
            {
                int groupStart = TagStart(text, groups[^1]);
                int groupEnd = EndOfElement(text, groupStart, GroupName);
                return string.Concat(text[..groupEnd], eol, groupIndent, block, text[groupEnd..]);
            }

            int close = text.LastIndexOf($"</{root.Name.LocalName}", StringComparison.Ordinal);
            int lineStart = text.LastIndexOf('\n', close) + 1;
            bool closeOnOwnLine = text.AsSpan(lineStart, close - lineStart).Trim().IsEmpty;
            return closeOnOwnLine
                ? string.Concat(text[..lineStart], groupIndent, block, eol, text[lineStart..])
                : string.Concat(text[..close], eol, groupIndent, block, eol, text[close..]);
        }

        int start = TagStart(text, target);
        string indent = IndentOf(text, start);
        string childIndent = target.Elements().FirstOrDefault() is { } first ? IndentOf(text, TagStart(text, first)) : indent + "  ";
        int tagEnd = TagEnd(text, start);
        if (text[tagEnd - 1] == '/')
        {
            // <PropertyGroup /> becomes an element with the new child
            string open = text[start..(tagEnd - 1)].TrimEnd();
            return string.Concat(text[..start], open, ">", eol, childIndent, element, eol, indent, $"</{GroupName}>", text[(tagEnd + 1)..]);
        }

        return string.Concat(text[..(tagEnd + 1)], eol, childIndent, element, text[(tagEnd + 1)..]);
    }

    /// <summary>
    /// Gets the offset of the <c>&lt;</c> that opens <paramref name="element" />.
    /// </summary>
    private static int TagStart(string text, XElement element)
    {
        var info = (IXmlLineInfo)element;
        int line = 1;
        int offset = 0;
        while (line < info.LineNumber)
        {
            int next = text.AsSpan(offset).IndexOfAny('\r', '\n');
            offset += next + (text[offset + next] == '\r' && offset + next + 1 < text.Length && text[offset + next + 1] == '\n' ? 2 : 1);
            line++;
        }

        // LinePosition is 1-based and points at the element name, after the '<'
        return offset + info.LinePosition - 2;
    }

    private static int EndOfElement(string text, int start, string name)
    {
        int tagEnd = TagEnd(text, start);
        return text[tagEnd - 1] == '/' ? tagEnd + 1 : text.IndexOf('>', text.IndexOf($"</{name}", tagEnd, StringComparison.Ordinal)) + 1;
    }

    private static string IndentOf(string text, int position)
    {
        int lineStart = text.LastIndexOfAny(['\r', '\n'], Math.Max(position - 1, 0)) + 1;
        if (position == 0)
        {
            return "";
        }

        ReadOnlySpan<char> before = text.AsSpan(lineStart, position - lineStart);
        return before.Trim().Length == 0 ? before.ToString() : "";
    }
}
