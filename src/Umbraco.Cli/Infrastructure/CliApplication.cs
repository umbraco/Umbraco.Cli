using System.CommandLine;
using System.CommandLine.Help;
using Microsoft.Extensions.DependencyInjection;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Deploy;
using Umbraco.Cli.Infrastructure.Output;
using Umbraco.Cli.New;

namespace Umbraco.Cli.Infrastructure;

/// <summary>
/// Parses the command line, composes the services for the invoked command and maps its outcome to an exit code.
/// </summary>
internal sealed class CliApplication
{
    private readonly IEnvironment _environment;
    private readonly TextWriter _stdout;
    private readonly TextWriter _stderr;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly Action<Command, Func<IServiceProvider>>? _extendRootCommand;
    private readonly GlobalOptions _globalOptions = new();
    private IServiceProvider? _services;

    public CliApplication(IEnvironment environment, TextWriter stdout, TextWriter stderr, Action<IServiceCollection>? configureServices = null, Action<Command, Func<IServiceProvider>>? extendRootCommand = null)
    {
        _environment = environment;
        _stdout = stdout;
        _stderr = stderr;
        _configureServices = configureServices;
        _extendRootCommand = extendRootCommand;
    }

    /// <summary>
    /// The program name shown in help: the tool command, not the assembly name that <see cref="RootCommand" /> would use.
    /// </summary>
    public const string ProgramName = "umbraco";

    /// <summary>
    /// POSIX bundling and response files are off, so a value typed on the wrong command reaches the command as it was typed.
    /// Bundling would split a value such as <c>-oHunter2</c> or <c>-hunter2</c> into a known option and the rest of the value, which then shows help or is repeated in a parse error.
    /// Response files would read a value such as <c>@hunter2</c> as a file name, repeated in a parse error when there's no such file, and spliced in as tokens when there is.
    /// As typed, it's refused without being repeated (see <see cref="GetErrorMessages" />, and <see cref="New.ForwardedTemplateOptions" /> for <c>umbraco new</c>).
    /// </summary>
    private static readonly ParserConfiguration ParserConfiguration = new() { EnablePosixBundling = false, ResponseFileTokenReplacer = null };

    public async Task<int> RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        ParseResult parseResult = Parse(args);
        GlobalSettings settings = _globalOptions.GetSettings(parseResult);

        var serviceCollection = new ServiceCollection();
        ServiceRegistration.AddCliServices(serviceCollection, settings, _environment, _stdout, _stderr);
        _configureServices?.Invoke(serviceCollection);

        await using ServiceProvider services = serviceCollection.BuildServiceProvider();
        _services = services;
        IReporter reporter = services.GetRequiredService<IReporter>();

        if (parseResult.Errors.Count > 0)
        {
            foreach (string message in GetErrorMessages(parseResult))
            {
                reporter.Error(message);
            }

            reporter.Info("Run with --help for usage.");
            return ExitCodes.Usage;
        }

        try
        {
            var configuration = new InvocationConfiguration
            {
                EnableDefaultExceptionHandler = false,
                Output = _stdout,
                Error = _stderr,

                // Ctrl+C is handled by Program, so commands can report that a remote operation continues
                ProcessTerminationTimeout = null,
            };

            return await parseResult.InvokeAsync(configuration, cancellationToken);
        }
        catch (Exception exception)
        {
            return ErrorHandler.Handle(exception, reporter, settings.Verbose);
        }
    }

    /// <summary>
    /// The parse errors to show. A token the parser didn't recognise may be a value typed on the wrong command (for example a secret),
    /// so the parser's errors that repeat it are replaced by errors that only name the clearly long option names among those tokens.
    /// </summary>
    internal static IReadOnlyList<string> GetErrorMessages(ParseResult parseResult)
    {
        string[] unmatched = parseResult.UnmatchedTokens.Where(token => token.Length > 0).ToArray();

        // The parser quotes the token in its error for each unmatched token; any other error that quotes one is dropped too, rather than repeat it
        var messages = parseResult.Errors
            .Select(error => error.Message)
            .Where(message => unmatched.Any(token => message.Contains($"'{token}'", StringComparison.Ordinal)) is false)
            .ToList();

        List<string> names = unmatched.Select(OptionTokens.GetSafeName).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        if (names.Count > 0)
        {
            messages.Add($"Unrecognized option{(names.Count == 1 ? string.Empty : "s")} {string.Join(", ", names)}.");
        }

        int unnamed = unmatched.Count(token => OptionTokens.GetSafeName(token) is null);
        if (unnamed > 0)
        {
            messages.Add(unnamed == 1
                ? "Unrecognized command or argument (not repeated, as it may be a value)."
                : $"{unnamed} unrecognized commands or arguments (not repeated, as they may be values).");
        }

        return messages;
    }

    /// <summary>
    /// Parses the command line with the CLI-wide parser settings, without invoking the command. Long option names are case-insensitive: when the
    /// command line has one in another case (<c>--Description</c>), it's parsed again with the option's own name (see <see cref="OptionTokens.MatchLongNameCase" />).
    /// </summary>
    internal ParseResult Parse(string[] args)
    {
        Command rootCommand = CreateRootCommand();
        ParseResult parseResult = rootCommand.Parse(args, ParserConfiguration);
        string[] matched = OptionTokens.MatchLongNameCase(args, parseResult);
        return ReferenceEquals(matched, args) ? parseResult : rootCommand.Parse(matched, ParserConfiguration);
    }

    internal Command CreateRootCommand()
    {
        var rootCommand = new Command(ProgramName, "Command-line tool for Umbraco products and services in development and CI pipelines.")
        {
            new HelpOption(),
            new VersionOption(),
        };
        _globalOptions.AddTo(rootCommand);
        rootCommand.Subcommands.Add(NewCommand.Create(GetServices));
        rootCommand.Subcommands.Add(CloudCommands.Create(GetServices));
        rootCommand.Subcommands.Add(DeployCommands.Create(GetServices));
        _extendRootCommand?.Invoke(rootCommand, GetServices);
        ShowHelpWhenNoSubcommand(rootCommand);
        return rootCommand;
    }

    /// <summary>
    /// Gives every command group (a command with subcommands and no action of its own) an action that shows its help and succeeds,
    /// so running a group on its own, such as <c>umbraco cloud</c>, lists what it contains instead of failing.
    /// A token after the group that isn't one of its subcommands is still a parse error.
    /// </summary>
    private static void ShowHelpWhenNoSubcommand(Command command)
    {
        if (command.Subcommands.Count > 0 && command.Action is null)
        {
            command.SetAction(parseResult => new HelpAction().Invoke(parseResult));
        }

        foreach (Command subcommand in command.Subcommands)
        {
            ShowHelpWhenNoSubcommand(subcommand);
        }
    }

    private IServiceProvider GetServices()
        => _services ?? throw new InvalidOperationException("Services are only available while a command is invoked.");
}
