namespace Umbraco.Cli.New;

/// <summary>
/// The packages to install, and the Products the Umbraco project ends up with.
/// </summary>
/// <param name="Packages">The packages to install, or already referenced.</param>
/// <param name="Products">The Products installed or already present, whose extras (template options, <c>.gitignore</c> rules and next steps) apply.</param>
internal sealed record PackagePlan(IReadOnlyList<PlannedPackage> Packages, IReadOnlyList<ProductCatalog.Product> Products)
{
    /// <summary>
    /// Plans the packages: with Umbraco Cloud, its packages and the Products it requires (and for a new project, the Products included with it);
    /// the selected Products; and the Integration packages whose Products are all present (installed or already referenced). A Product's
    /// packages depend on whether the project is for Umbraco Cloud (such as Umbraco.Deploy.Cloud or Umbraco.Deploy.OnPrem).
    /// </summary>
    /// <param name="catalog">The Product catalogue.</param>
    /// <param name="cloud">Whether the Umbraco project is for Umbraco Cloud.</param>
    /// <param name="selectedKeys">The keys of the Products chosen with <c>--add</c> or at the prompt.</param>
    /// <param name="referenced">The top-level package references of the Umbraco project (ID to version).</param>
    /// <param name="existingProject">Whether the Umbraco project already existed: it then only gets the Products Umbraco Cloud requires,
    /// and the ones included with Umbraco Cloud only when selected.</param>
    public static PackagePlan Create(ProductCatalog catalog, bool cloud, IReadOnlyCollection<string> selectedKeys, IReadOnlyDictionary<string, string> referenced, bool existingProject = false)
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
            bool included = product.IsIncluded(cloud, existingProject);
            bool selected = selectedKeys.Contains(product.Key, StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<string> productPackages = product.GetPackages(cloud);
            if (included || selected)
            {
                foreach (string id in productPackages)
                {
                    Add(id, included ? PlannedPackage.RequiredReason : $"--add {product.Key}");
                }

                present.Add(product);
            }
            else if (productPackages.All(referenced.ContainsKey))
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
