namespace Umbraco.Cli.Infrastructure;

/// <summary>
/// The Unix file modes of the files and folders the CLI creates for secrets: readable by the current user only.
/// </summary>
internal static class UserOnlyModes
{
    /// <summary>
    /// <c>600</c>.
    /// </summary>
    public const UnixFileMode File = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// <c>700</c>.
    /// </summary>
    public const UnixFileMode Directory = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
}
