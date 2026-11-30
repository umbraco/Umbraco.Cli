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
    /// Writes the file, creating its folder.
    /// </summary>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        AtomicFile.WriteAllBytes(path, _editor.ToBytes());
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
    /// Finds the property path whose names joined with <c>:</c> equal the key, case-insensitively; <c>null</c> if there is none.
    /// </summary>
    private string[]? Resolve(string key) => Resolve(key, []);

    private string[]? Resolve(string remaining, string[] parent)
    {
        IReadOnlyList<string> names = _editor.GetMemberNames(parent);

        // The last property of a name wins, like in .NET configuration
        for (int i = names.Count - 1; i >= 0; i--)
        {
            string name = names[i];
            string[] path = [.. parent, name];
            if (string.Equals(name, remaining, StringComparison.OrdinalIgnoreCase))
            {
                if (_editor.GetNode(path) is not JsonObject)
                {
                    return path;
                }
            }
            else if (remaining.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)
                && _editor.GetNode(path) is JsonObject
                && Resolve(remaining[(name.Length + 1)..], path) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
