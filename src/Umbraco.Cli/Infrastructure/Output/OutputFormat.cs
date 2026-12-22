namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// The format of command results written to stdout.
/// </summary>
internal enum OutputFormat
{
    Text,
    Json,
    Yaml,
    Tsv,

    /// <summary>
    /// No result on stdout: progress, warnings and errors still go to stderr, and the exit code is the same.
    /// </summary>
    None,
}
