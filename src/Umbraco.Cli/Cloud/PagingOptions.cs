using System.CommandLine;

namespace Umbraco.Cli.Cloud;

/// <summary>
/// The options that choose a page of a listing.
/// </summary>
internal sealed class PagingOptions(string items)
{
    public Option<int?> Take { get; } = new("--take") { Description = $"The number of {items} to list (default: {PagingSettings.DefaultTake}, maximum: {PagingSettings.MaxTake})." };

    public Option<int?> Skip { get; } = new("--skip") { Description = $"The number of {items} to skip (default: 0)." };

    public void AddTo(Command command)
    {
        command.Options.Add(Take);
        command.Options.Add(Skip);

        command.Validators.Add(result =>
        {
            if (result.GetValue(Take) is < 1)
            {
                result.AddError("--take must be at least 1.");
            }
            else if (result.GetValue(Take) is > PagingSettings.MaxTake)
            {
                result.AddError($"--take can be at most {PagingSettings.MaxTake}; use --skip to page further.");
            }
            else if (result.GetValue(Skip) is < 0)
            {
                result.AddError("--skip can't be negative.");
            }
        });
    }

    public PagingSettings GetSettings(ParseResult parseResult)
        => new(parseResult.GetValue(Skip) ?? 0, parseResult.GetValue(Take) ?? PagingSettings.DefaultTake);
}
