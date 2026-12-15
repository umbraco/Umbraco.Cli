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
    /// Gets the Products that can be added with <c>--add</c> or at the prompt: those the Umbraco project doesn't get anyway
    /// (see <see cref="Product.IsIncluded" />).
    /// </summary>
    /// <param name="cloud">Whether the Umbraco project is for Umbraco Cloud.</param>
    /// <param name="existingProject">Whether the Umbraco project already existed, so it doesn't get the Products included with Umbraco Cloud.</param>
    public IReadOnlyList<Product> GetAddable(bool cloud, bool existingProject = false)
        => Products.Where(product => product.IsIncluded(cloud, existingProject) is false).ToList();

    /// <summary>
    /// Validates the keys given with <c>--add</c> (case-insensitively).
    /// </summary>
    public void ValidateAddKeys(IReadOnlyList<string> keys)
    {
        foreach (string key in keys)
        {
            _ = FindProduct(key) ?? throw new UsageException(
                $"'{key}' is not a Product that can be added.",
                $"Use --add with one of: {string.Join(", ", Products.Select(candidate => candidate.Key))}.");
        }
    }

    /// <summary>
    /// A Product: an installable Umbraco add-on made up of one or more packages, with what it adds to a new Umbraco project.
    /// </summary>
    internal sealed class Product
    {
        public string Key { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the Product's packages for an Umbraco project that isn't for Umbraco Cloud (and for one that is, without <see cref="CloudPackages" />).
        /// </summary>
        public List<string> Packages { get; set; } = [];

        /// <summary>
        /// Gets or sets the Product's packages for an Umbraco Cloud project, when they differ from <see cref="Packages" />.
        /// </summary>
        public List<string> CloudPackages { get; set; } = [];

        /// <summary>
        /// Gets or sets a value indicating whether the Product comes with Umbraco Cloud: a new Umbraco Cloud project gets it without being asked,
        /// and an existing one is offered it.
        /// </summary>
        public bool IncludedWithCloud { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether Umbraco Cloud requires the Product: every Umbraco Cloud project gets it, new or existing.
        /// </summary>
        public bool RequiredByCloud { get; set; }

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

        /// <summary>
        /// Gets or sets the Product's next steps for an Umbraco Cloud project, when they differ from <see cref="NextSteps" />, in the same format.
        /// </summary>
        public List<string> CloudNextSteps { get; set; } = [];

        /// <summary>
        /// Gets the Product's packages for an Umbraco project that is or isn't for Umbraco Cloud.
        /// </summary>
        public IReadOnlyList<string> GetPackages(bool cloud) => cloud && CloudPackages.Count > 0 ? CloudPackages : Packages;

        /// <summary>
        /// Gets the Product's next steps for an Umbraco project that is or isn't for Umbraco Cloud.
        /// </summary>
        public IReadOnlyList<string> GetNextSteps(bool cloud) => cloud && CloudNextSteps.Count > 0 ? CloudNextSteps : NextSteps;

        /// <summary>
        /// Gets whether the Umbraco project gets the Product without it being chosen: an Umbraco Cloud project gets the Products Umbraco Cloud
        /// requires, and a new one also the Products included with Umbraco Cloud.
        /// </summary>
        public bool IsIncluded(bool cloud, bool existingProject) => cloud && (RequiredByCloud || (IncludedWithCloud && existingProject is false));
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
