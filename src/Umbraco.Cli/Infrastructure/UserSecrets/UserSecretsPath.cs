namespace Umbraco.Cli.Infrastructure.UserSecrets;

/// <summary>
/// Locates the <c>secrets.json</c> of a <c>UserSecretsId</c>, where .NET (<c>dotnet user-secrets</c> and the configuration provider) keeps it.
/// </summary>
internal static class UserSecretsPath
{
    /// <summary>
    /// Gets the path of the secrets file of <paramref name="userSecretsId" />.
    /// </summary>
    /// <remarks>
    /// Mirrors <c>Microsoft.Extensions.Configuration.UserSecrets.PathHelper.GetSecretsPathFromSecretsId</c>: the root is <c>APPDATA</c>, else <c>HOME</c>, else the application data folder, else the user profile;
    /// with <c>APPDATA</c> set the file is in <c>Microsoft/UserSecrets</c>, otherwise in <c>.microsoft/usersecrets</c>.
    /// </remarks>
    /// <exception cref="CliException"><paramref name="userSecretsId" /> isn't a valid ID (it would point outside the user secrets folder).</exception>
    public static string For(string userSecretsId, IEnvironment environment)
    {
        if (IsValidId(userSecretsId) is false)
        {
            throw new CliException($"The UserSecretsId '{userSecretsId}' isn't valid: it must be a file name that doesn't contain path separators.");
        }

        string? appData = NullIfEmpty(environment.GetVariable("APPDATA"));
        string root = appData
            ?? NullIfEmpty(environment.GetVariable("HOME"))
            ?? NullIfEmpty(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData))
            ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        return appData is not null
            ? Path.Combine(root, "Microsoft", "UserSecrets", userSecretsId, "secrets.json")
            : Path.Combine(root, ".microsoft", "usersecrets", userSecretsId, "secrets.json");
    }

    /// <summary>
    /// Gets whether <paramref name="userSecretsId" /> can be used as a folder name inside the user secrets folder.
    /// </summary>
    public static bool IsValidId(string userSecretsId)
        => string.IsNullOrWhiteSpace(userSecretsId) is false
            && userSecretsId is not ("." or "..")
            && userSecretsId[^1] is not (' ' or '.')
            && userSecretsId.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && userSecretsId.IndexOfAny(['/', '\\']) < 0;

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
