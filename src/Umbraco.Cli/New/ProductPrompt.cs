using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.New;

/// <summary>
/// Asks which optional Umbraco Products to add.
/// </summary>
internal sealed class ProductPrompt(IPrompter prompter)
{
    /// <summary>
    /// Asks which of the offered Products should be added, without prompting when none are offered.
    /// </summary>
    /// <returns>The keys of the selected Products.</returns>
    public async Task<IReadOnlyList<string>> SelectAsync(IReadOnlyList<ProductCatalog.Product> offered, CancellationToken cancellationToken)
    {
        if (offered.Count == 0)
        {
            return [];
        }

        IReadOnlyList<string> labels = offered.Select(product => $"{product.Name} ({product.Key})").ToList();
        IReadOnlyList<string> selected = await prompter.SelectManyAsync("Which Umbraco Products should be added?", labels, cancellationToken);
        return offered.Where(product => selected.Contains($"{product.Name} ({product.Key})")).Select(product => product.Key).ToList();
    }
}
