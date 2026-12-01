using System.Text.Json;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.New;

/// <summary>
/// The Products a new Umbraco project can get, their Integration packages, and what Umbraco Cloud adds: its packages and the Products included with it.
/// </summary>
internal sealed class ProductCatalog
{
    public List<Product> Products { get; set; } = [];

    public List<IntegrationPackage> IntegrationPackages { get; set; } = [];

    public CloudSettings Cloud { get; set; } = new();

    /// <summary>
    /// Loads the catalogue embedded in the CLI.
    /// </summary>
    public static ProductCatalog LoadEmbedded()
    {
        using Stream stream = typeof(ProductCatalog).Assembly.GetManifestResourceStream("catalog.json")
            ?? throw new InvalidOperationException("The embedded Product catalogue is missing.");

        return JsonSerializer.Deserialize(stream, CatalogJsonContext.Default.ProductCatalog)
            ?? throw new InvalidOperationException("The embedded Product catalogue is empty.");
    }

    public Product? FindProduct(string key) => Products.FirstOrDefault(product => string.Equals(product.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gets the Products that can be added with <c>--add</c> or at the prompt: those not included with Umbraco Cloud.
    /// </summary>
    public IReadOnlyList<Product> GetAddable() => Products.Where(product => product.IncludedWithCloud is false).ToList();

    /// <summary>
    /// Validates the keys given with <c>--add</c> (case-insensitively).
    /// </summary>
    public void ValidateAddKeys(IReadOnlyList<string> keys)
    {
        foreach (string key in keys)
        {
            Product product = FindProduct(key) ?? throw new UsageException(
                $"'{key}' is not a Product that can be added.",
                $"Use --add with one of: {string.Join(", ", GetAddable().Select(candidate => candidate.Key))}.");
            if (product.IncludedWithCloud)
            {
                throw new UsageException(
                    $"'{product.Key}' is included with Umbraco Cloud and can't be added.",
                    $"Use --cloud to create an Umbraco Cloud project, which includes {product.Name}.");
            }
        }
    }

    /// <summary>
    /// A Product: an installable Umbraco add-on made up of one or more packages, with what it adds to a new Umbraco project.
    /// </summary>
    internal sealed class Product
    {
        public string Key { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public List<string> Packages { get; set; } = [];

        /// <summary>
        /// Gets or sets a value indicating whether the Product is always installed with Umbraco Cloud, and never without it (so it can't be added).
        /// </summary>
        public bool IncludedWithCloud { get; set; }

        /// <summary>
        /// Gets or sets the options the Product passes to the <c>umbraco</c> template.
        /// </summary>
        public List<string> TemplateOptions { get; set; } = [];

        /// <summary>
        /// Gets or sets the rules the Product appends to the Umbraco project's <c>.gitignore</c>.
        /// </summary>
        public string? GitignoreRules { get; set; }

        /// <summary>
        /// Gets or sets the Product's next steps, one per numbered step: the first line is the step, the following lines are commands,
        /// with <c>{projectPath}</c> for the path of the project file.
        /// </summary>
        public List<string> NextSteps { get; set; } = [];
    }

    /// <summary>
    /// A package that makes two or more Products work together.
    /// </summary>
    internal sealed class IntegrationPackage
    {
        public string Package { get; set; } = string.Empty;

        public List<string> Products { get; set; } = [];
    }

    /// <summary>
    /// What Umbraco Cloud adds: its packages, and the majors the embedded Cloud scaffold files were verified against.
    /// </summary>
    internal sealed class CloudSettings
    {
        public List<string> Packages { get; set; } = [];

        public List<int> VerifiedMajors { get; set; } = [];
    }
}
