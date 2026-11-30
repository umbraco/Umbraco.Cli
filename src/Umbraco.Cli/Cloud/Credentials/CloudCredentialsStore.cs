using System.Text.Json;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Cloud.Credentials;

/// <summary>
/// Reads and writes the <see cref="CloudCredentialsFile" /> of each project in <c>{dataDirectory}/credentials</c>, readable by the current user only on Unix.
/// </summary>
internal sealed class CloudCredentialsStore(string dataDirectory)
{
    private const UnixFileMode UserOnlyFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode UserOnlyDirectory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>
    /// Gets the path of the file of the project.
    /// </summary>
    /// <exception cref="UsageException"><paramref name="projectId" /> isn't a GUID.</exception>
    public string PathFor(string projectId)
        => Path.Combine(dataDirectory, "credentials", $"{ProjectIds.Normalize(projectId)}.json");

    /// <summary>
    /// Reads the file of the project; <c>null</c> when there's none.
    /// </summary>
    /// <exception cref="CliException">The file can't be read or isn't a credentials file (the message names the file, never its content).</exception>
    public CloudCredentialsFile? Read(string projectId)
    {
        string path = PathFor(projectId);
        if (File.Exists(path) is false)
        {
            return null;
        }

        try
        {
            using FileStream stream = File.OpenRead(path);
            return JsonSerializer.Deserialize(stream, CliJsonContext.Default.CloudCredentialsFile)
                ?? throw new JsonException();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // The exception's message can quote the file, which holds the CI/CD API key
            throw new CliException(
                $"The CLI's credentials file {path} can't be read.",
                hint: "Delete it, then run 'umbraco cloud configuration init' to save the CI/CD API key again.");
        }
    }

    /// <summary>
    /// Writes the file of its project, replacing an existing one atomically.
    /// </summary>
    public void Write(CloudCredentialsFile file)
    {
        string path = PathFor(file.ProjectId);
        string directory = Path.GetDirectoryName(path)!;
        FileStreamOptions options = new() { Mode = FileMode.Create, Access = FileAccess.Write };
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(directory);
        }
        else
        {
            Directory.CreateDirectory(directory, UserOnlyDirectory);
            options.UnixCreateMode = UserOnlyFile;
        }

        string temporary = $"{path}.tmp";
        using (FileStream stream = new(temporary, options))
        {
            JsonSerializer.Serialize(stream, file, CliJsonContext.Default.CloudCredentialsFile);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
