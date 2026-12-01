using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Umbraco.Cli.Infrastructure.Json;

namespace Umbraco.Cli.Infrastructure.UserSecrets;

/// <summary>
/// A .NET user secrets file (<c>secrets.json</c>), edited in place so the developer's own keys, comments, BOM and formatting survive.
/// </summary>
internal sealed class UserSecretsFile
{
    private readonly JsonDocumentEditor _editor;

    private UserSecretsFile(JsonDocumentEditor editor) => _editor = editor;

    /// <summary>
    /// Reads the file; a missing, empty or whitespace-only file is an empty object.
    /// </summary>
    public static UserSecretsFile Load(string path)
    {
        byte[] content = File.Exists(path) ? File.ReadAllBytes(path) : [];
        bool isBlank = Encoding.UTF8.GetString(content).Trim('\uFEFF', ' ', '\t', '\r', '\n').Length == 0;
        return new UserSecretsFile(isBlank ? JsonDocumentEditor.Parse("{}") : JsonDocumentEditor.Parse(content));
    }

    /// <summary>
    /// Gets the values by configuration key (segments joined with <c>:</c>), the way .NET's JSON configuration provider sees them.
    /// Arrays and values that aren't strings are represented by their JSON text.
    /// </summary>
    public IReadOnlyDictionary<string, string> Flatten()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using JsonDocument document = JsonDocument.Parse(_editor.ToString(), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        Flatten(document.RootElement, prefix: null, values);
        return values;
    }

    /// <summary>
    /// Sets the value of a configuration key: replaces it where it already is (flat, nested or mixed), otherwise adds it as a flat top-level key.
    /// </summary>
    public void Set(string key, string value)
        => _editor.Set(Resolve(key) ?? [key], JsonValue.Create(value));

    /// <summary>
    /// Removes a configuration key wherever it is (flat, nested or mixed).
    /// </summary>
    /// <returns><c>true</c> if the key existed.</returns>
    public bool Remove(string key)
    {
        string[]? path = Resolve(key);
        return path is not null && _editor.Remove(path);
    }

    /// <summary>
    /// Writes the file, creating its folder. On Unix a new folder and file are readable by the current user only, as they hold secrets; an existing file keeps its mode.
    /// </summary>
    public void Save(string path)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UserOnlyModes.Directory);
        }

        AtomicFile.WriteAllBytes(path, _editor.ToBytes(), UserOnlyModes.File);
    }

    private static void Flatten(JsonElement element, string? prefix, Dictionary<string, string> values)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    Flatten(property.Value, prefix is null ? property.Name : $"{prefix}:{property.Name}", values);
                }

                break;
            case JsonValueKind.Array:
                // Like .NET's JSON configuration provider, the element index is a key segment
                int index = 0;
                foreach (JsonElement item in element.EnumerateArray())
                {
                    Flatten(item, $"{prefix}:{index++}", values);
                }

                break;
            case JsonValueKind.String:
                values[prefix!] = element.GetString()!;
                break;
            case JsonValueKind.Null:
                values[prefix!] = string.Empty;
                break;
            default:
                values[prefix!] = element.GetRawText();
                break;
        }
    }

    /// <summary>
    /// Gets whether <paramref name="key" /> addresses a value inside <paramref name="node" />, where array elements are addressed by their index.
    /// </summary>
    private static bool HasKey(JsonNode? node, string key)
    {
        switch (node)
        {
            case JsonArray array:
                string[] parts = key.Split(':', 2);
                return int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index)
                    && index < array.Count
                    && HasKey(array[index], parts.Length > 1 ? parts[1] : string.Empty);
            case JsonObject obj:
                return key.Length > 0 && obj.Any(member =>
                    (string.Equals(member.Key, key, StringComparison.OrdinalIgnoreCase) && HasKey(member.Value, string.Empty))
                    || (key.StartsWith(member.Key + ":", StringComparison.OrdinalIgnoreCase) && HasKey(member.Value, key[(member.Key.Length + 1)..])));
            default:
                return key.Length == 0;
        }
    }

    /// <summary>
    /// Finds the property path whose names joined with <c>:</c> equal the key, case-insensitively; <c>null</c> if there is none.
    /// </summary>
    /// <exception cref="CliException">The key addresses an array element, which can't be edited in place (adding a flat key would duplicate it).</exception>
    private string[]? Resolve(string key) => Resolve(key, key, []);

    private string[]? Resolve(string key, string remaining, string[] parent)
    {
        IReadOnlyList<string> names = _editor.GetMemberNames(parent);

        // The last property of a name wins, like in .NET configuration
        for (int i = names.Count - 1; i >= 0; i--)
        {
            string name = names[i];
            string[] path = [.. parent, name];
            JsonNode? node = _editor.GetNode(path);
            if (string.Equals(name, remaining, StringComparison.OrdinalIgnoreCase))
            {
                if (node is not (JsonObject or JsonArray))
                {
                    return path;
                }
            }
            else if (remaining.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase))
            {
                string rest = remaining[(name.Length + 1)..];
                if (node is JsonObject)
                {
                    if (Resolve(key, rest, path) is { } found)
                    {
                        return found;
                    }
                }
                else if (node is JsonArray && HasKey(node, rest))
                {
                    throw new CliException($"The user secret '{key}' is an array element, which the CLI can't edit in place.", hint: "Edit it in secrets.json yourself.");
                }
            }
        }

        return null;
    }
}
