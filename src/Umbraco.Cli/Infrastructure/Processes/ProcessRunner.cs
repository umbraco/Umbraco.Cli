using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Umbraco.Cli.Cloud;

namespace Umbraco.Cli.Infrastructure.Processes;

/// <inheritdoc />
internal sealed class ProcessRunner : IProcessRunner
{
    /// <summary>
    /// The environment variables that are removed from every child process (the CI/CD API key must never reach one).
    /// </summary>
    internal static readonly string[] HiddenVariables = [CloudCredentialsResolver.ApiKeyVariable];

    public async Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, string workingDirectory, CancellationToken cancellationToken)
    {
        using Process process = StartProcess(fileName, arguments, workingDirectory);

        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
        Task<string> standardError = process.StandardError.ReadToEndAsync(cancellationToken);
        await WaitForExitAsync(process, cancellationToken);

        return new ProcessResult(process.ExitCode, await standardOutput, await standardError);
    }

    public async Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, string workingDirectory, Action<string> onOutputLine, CancellationToken cancellationToken)
    {
        using Process process = StartProcess(fileName, arguments, workingDirectory);

        // The two streams are read on different threads, so the callback is serialized
        object gate = new();
        Task<string> standardOutput = ReadLinesAsync(process.StandardOutput, gate, onOutputLine, cancellationToken);
        Task<string> standardError = ReadLinesAsync(process.StandardError, gate, onOutputLine, cancellationToken);
        await WaitForExitAsync(process, cancellationToken);

        return new ProcessResult(process.ExitCode, await standardOutput, await standardError);
    }

    private static async Task<string> ReadLinesAsync(StreamReader reader, object gate, Action<string> onOutputLine, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            builder.AppendLine(line);
            lock (gate)
            {
                onOutputLine(line);
            }
        }

        return builder.ToString();
    }

    private static async Task WaitForExitAsync(Process process, CancellationToken cancellationToken)
    {
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
    }

    private static Process StartProcess(string fileName, IReadOnlyList<string> arguments, string workingDirectory)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (string variable in HiddenVariables)
        {
            startInfo.Environment.Remove(variable);
        }

        var process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            process.Dispose();
            throw new CliException($"Could not run '{fileName}': {exception.Message}", ExitCodes.Error, $"Make sure '{fileName}' is installed and on the PATH.", exception);
        }

        return process;
    }
}
