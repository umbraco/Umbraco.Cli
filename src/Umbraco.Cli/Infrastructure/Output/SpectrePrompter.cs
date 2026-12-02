using Spectre.Console;

namespace Umbraco.Cli.Infrastructure.Output;

/// <summary>
/// Prompts on stderr using Spectre.Console.
/// </summary>
internal sealed class SpectrePrompter : IPrompter
{
    private readonly IAnsiConsole _console;

    public SpectrePrompter(IAnsiConsole console) => _console = console;

    public Task<string> SelectAsync(string title, IReadOnlyList<string> choices, CancellationToken cancellationToken)
        => new SelectionPrompt<string>().Title(Markup.Escape(title)).AddChoices(choices).UseConverter(Markup.Escape).ShowAsync(_console, cancellationToken);

    public async Task<IReadOnlyList<string>> SelectManyAsync(string title, IReadOnlyList<string> choices, CancellationToken cancellationToken)
        => await new MultiSelectionPrompt<string>()
            .Title(Markup.Escape(title))
            .NotRequired()
            .InstructionsText("[grey](Press [blue]<space>[/] to select, [green]<enter>[/] to accept)[/]")
            .AddChoices(choices)
            .UseConverter(Markup.Escape)
            .ShowAsync(_console, cancellationToken);

    public Task<string> AskAsync(string question, string defaultValue, CancellationToken cancellationToken)
    {
        // Without a default, an empty answer is asked again instead of showing an empty "()" default
        var prompt = new TextPrompt<string>(Markup.Escape(question));
        return (defaultValue.Length == 0 ? prompt : prompt.DefaultValue(defaultValue)).ShowAsync(_console, cancellationToken);
    }

    public Task<string> AskOptionalAsync(string question, CancellationToken cancellationToken)
        => new TextPrompt<string>(Markup.Escape(question)).AllowEmpty().ShowAsync(_console, cancellationToken);

    public Task<string> AskSecretAsync(string question, CancellationToken cancellationToken)
        => new TextPrompt<string>(Markup.Escape(question)).Secret().ShowAsync(_console, cancellationToken);

    public Task<string> AskOptionalSecretAsync(string question, CancellationToken cancellationToken)
        => new TextPrompt<string>(Markup.Escape(question)).Secret().AllowEmpty().ShowAsync(_console, cancellationToken);

    public Task<bool> ConfirmAsync(string question, bool defaultValue, CancellationToken cancellationToken)
        => new ConfirmationPrompt(Markup.Escape(question)) { DefaultValue = defaultValue }.ShowAsync(_console, cancellationToken);
}
