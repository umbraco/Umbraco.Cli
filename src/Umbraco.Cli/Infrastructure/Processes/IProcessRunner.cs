namespace Umbraco.Cli.Infrastructure.Processes;

/// <summary>
/// Runs external processes (git, dotnet) and captures their output.
/// </summary>
internal interface IProcessRunner
{
    /// <exception cref="CliException">The executable could not be started (for example, because it is not installed).</exception>
    Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken);

    /// <summary>
    /// Runs a process and passes each line it writes (to standard output or standard error) to <paramref name="onOutputLine" /> as it arrives; the output is also returned.
    /// </summary>
    /// <exception cref="CliException">The executable could not be started (for example, because it is not installed).</exception>
    Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, string workingDirectory, Action<string> onOutputLine, CancellationToken cancellationToken);
}
