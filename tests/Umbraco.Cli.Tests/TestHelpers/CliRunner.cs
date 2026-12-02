using System.CommandLine;
using Microsoft.Extensions.DependencyInjection;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.TestHelpers;

/// <summary>
/// Runs the CLI in-process with captured stdout and stderr.
/// </summary>
internal static class CliRunner
{
    public static Task<CliResult> RunAsync(IEnvironment environment, Action<IServiceCollection>? configureServices, params string[] args) => RunAsync(environment, configureServices, null, args);

    /// <summary>
    /// Runs the CLI with <paramref name="extendRootCommand" /> adding commands that are not registered in the CLI, such as the unregistered <c>umbraco cloud prepare</c>.
    /// </summary>
    public static async Task<CliResult> RunAsync(IEnvironment environment, Action<IServiceCollection>? configureServices, Action<Command, Func<IServiceProvider>>? extendRootCommand, params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var application = new CliApplication(environment, stdout, stderr, configureServices, extendRootCommand);

        int exitCode = await application.RunAsync(args);
        return new CliResult(exitCode, stdout.ToString(), stderr.ToString());
    }

    public static Task<CliResult> RunAsync(params string[] args) => RunAsync(new FakeEnvironment(), null, args);
}
