using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.Infrastructure.Processes;

namespace Umbraco.Cli.Cloud.Artifacts;

/// <summary>
/// Publishes a site with <c>dotnet publish</c>, so that the result can be uploaded as an Artifact.
/// </summary>
internal sealed class ArtifactPublisher(IDotnetCli dotnet, IEnvironment environment, IReporter reporter, TimeProvider timeProvider)
{
    /// <summary>
    /// The build configuration to publish in when none is given.
    /// </summary>
    public const string DefaultConfiguration = "Release";

    /// <summary>
    /// The most lines of <c>dotnet publish</c> output that a failure message shows.
    /// </summary>
    internal const int MaxErrorLines = 20;

    /// <summary>
    /// Publishes <paramref name="projectPath" /> to <paramref name="outputDirectory" />.
    /// </summary>
    /// <exception cref="CliException">The publish fails (the message holds the error lines of its output).</exception>
    public async Task PublishAsync(string projectPath, string? configuration, string outputDirectory, CancellationToken cancellationToken)
    {
        string effectiveConfiguration = configuration ?? DefaultConfiguration;
        reporter.Info($"Publishing {Path.GetRelativePath(environment.CurrentDirectory, projectPath)} ({effectiveConfiguration}).");

        long start = timeProvider.GetTimestamp();
        ProcessResult result = await dotnet.PublishAsync(projectPath, effectiveConfiguration, outputDirectory, reporter.Verbose, cancellationToken);

        if (result.ExitCode != 0)
        {
            IReadOnlyList<string> errorLines = ErrorLines(result.StandardOutput + Environment.NewLine + result.StandardError);
            string message = errorLines.Count > 0
                ? $"dotnet publish failed (exit code {result.ExitCode}):{Environment.NewLine}{string.Join(Environment.NewLine, errorLines)}"
                : $"dotnet publish failed (exit code {result.ExitCode}) without any output.";
            throw new CliException(
                message,
                ExitCodes.Error,
                "Run with --verbose to see the full output of dotnet publish.");
        }

        reporter.Info($"Published in {Durations.Format(timeProvider.GetElapsedTime(start))}.");
    }

    /// <summary>
    /// Gets the distinct error lines of <c>dotnet publish</c> output, or its last lines when there are none.
    /// </summary>
    internal static IReadOnlyList<string> ErrorLines(string output)
    {
        string[] lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        List<string> errors = lines
            .Where(line => line.Contains(": error ", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .Take(MaxErrorLines)
            .ToList();

        return errors.Count > 0 ? errors : lines.TakeLast(MaxErrorLines).ToList();
    }
}
