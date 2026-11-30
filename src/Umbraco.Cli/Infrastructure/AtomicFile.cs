namespace Umbraco.Cli.Infrastructure;

/// <summary>
/// Writes files so that a failure never leaves a half-written file behind.
/// </summary>
internal static class AtomicFile
{
    /// <summary>
    /// Writes to a temporary file in the same folder that then replaces <paramref name="path" />, keeping the Unix file mode and writing through a symbolic link to its target.
    /// On Unix the temporary file is created with its final mode, so the content is never readable by more users than the file will be.
    /// </summary>
    /// <param name="path">The file to write.</param>
    /// <param name="content">The content.</param>
    /// <param name="createMode">The Unix file mode of a new file (ignored on Windows); <c>null</c> for the default, which the umask decides.</param>
    public static void WriteAllBytes(string path, byte[] content, UnixFileMode? createMode = null)
    {
        string fullPath = Path.GetFullPath(path);
        string targetPath = new FileInfo(fullPath).LinkTarget is null
            ? fullPath
            : File.ResolveLinkTarget(fullPath, returnFinalTarget: true)?.FullName ?? fullPath;
        string directory = Path.GetDirectoryName(targetPath)!;
        string temporaryPath = Path.Combine(directory, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        UnixFileMode? existingMode = null;
        if (!OperatingSystem.IsWindows())
        {
            existingMode = File.Exists(targetPath) ? File.GetUnixFileMode(targetPath) : null;
            options.UnixCreateMode = existingMode ?? createMode;
        }

        try
        {
            using (var stream = new FileStream(temporaryPath, options))
            {
                stream.Write(content);
            }

            if (existingMode is { } mode && !OperatingSystem.IsWindows())
            {
                // The umask can have taken bits off the mode it was created with
                File.SetUnixFileMode(temporaryPath, mode);
            }

            File.Move(temporaryPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
