namespace Umbraco.Cli.New;

/// <summary>
/// The packages to install, and the Products the Umbraco project ends up with.
/// </summary>
/// <param name="Packages">The packages to install, or already referenced.</param>
/// <param name="Products">The Products installed or already present, whose extras (template options, <c>.gitignore</c> rules and next steps) apply.</param>
internal sealed record PackagePlan(IReadOnlyList<PlannedPackage> Packages, IReadOnlyList<ProductCatalog.Product> Products)
{
    /// <summary>
    /// Plans the packages: with Umbraco Cloud, its packages and the Products included with it; the selected Products; and the Integration packages
    /// whose Products are all present (installed or already referenced).
    /// </summary>
    /// <param name="catalog">The Product catalogue.</param>
    /// <param name="cloud">Whether the Umbraco project is for Umbraco Cloud.</param>
    /// <param name="selectedKeys">The keys of the Products chosen with <c>--add</c> or at the prompt.</param>
    /// <param name="referenced">The top-level package references of the Umbraco project (ID to version).</param>
    public static PackagePlan Create(ProductCatalog catalog, bool cloud, IReadOnlyCollection<string> selectedKeys, IReadOnlyDictionary<string, string> referenced)
    {
        var packages = new List<PlannedPackage>();
        void Add(string id, string reason)
        {
            if (packages.Any(package => string.Equals(package.Id, id, StringComparison.OrdinalIgnoreCase)) is false)
            {
                packages.Add(new PlannedPackage(id, reason, referenced.TryGetValue(id, out string? version) ? version : null));
            }
        }

        if (cloud)
        {
            foreach (string id in catalog.Cloud.Packages)
            {
                Add(id, PlannedPackage.RequiredReason);
            }
        }

        var present = new List<ProductCatalog.Product>();
        foreach (ProductCatalog.Product product in catalog.Products)
        {
            bool included = cloud && product.IncludedWithCloud;
            bool selected = product.IncludedWithCloud is false && selectedKeys.Contains(product.Key, StringComparer.OrdinalIgnoreCase);
            if (included || selected)
            {
                foreach (string id in product.Packages)
                {
                    Add(id, included ? PlannedPackage.RequiredReason : $"--add {product.Key}");
                }

                present.Add(product);
            }
            else if (product.Packages.All(referenced.ContainsKey))
            {
                present.Add(product);
            }
        }

        foreach (ProductCatalog.IntegrationPackage integration in catalog.IntegrationPackages)
        {
            if (integration.Products.All(key => present.Any(product => string.Equals(product.Key, key, StringComparison.OrdinalIgnoreCase))))
            {
                Add(integration.Package, PlannedPackage.IntegrationReason);
            }
        }

        return new PackagePlan(packages, present);
    }
}
