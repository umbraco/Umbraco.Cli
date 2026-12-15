using NUnit.Framework;
using Umbraco.Cli.New;

namespace Umbraco.Cli.Tests.New;

[TestFixture]
public class PackagePlanTests
{
    private static readonly ProductCatalog Catalog = ProductCatalog.LoadEmbedded();

    [Test]
    public void EmbeddedCatalog_HasTheCloudPackagesDeployAndForms()
    {
        Assert.That(Catalog.Cloud.Packages, Is.EqualTo(new[] { "Umbraco.Cloud.Cms", "Umbraco.Cloud.StorageProviders.AzureBlob" }));
        Assert.That(Catalog.FindProduct("deploy")!.RequiredByCloud, Is.True);
        Assert.That(Catalog.FindProduct("deploy")!.GetPackages(cloud: true), Is.EqualTo(new[] { "Umbraco.Deploy.Cloud" }));
        Assert.That(Catalog.FindProduct("deploy")!.GetPackages(cloud: false), Is.EqualTo(new[] { "Umbraco.Deploy.OnPrem" }));
        Assert.That(Catalog.FindProduct("deploy")!.TemplateOptions, Is.EqualTo(new[] { "--no-nodes-view-path", "~/umbraco/UmbracoWebsite/Deploy/NoNodes.cshtml" }));
        Assert.That(Catalog.FindProduct("deploy")!.GitignoreRules, Does.Contain("/umbraco/Deploy/deploy*"));
        Assert.That(Catalog.FindProduct("deploy")!.GetNextSteps(cloud: false), Has.Count.EqualTo(2).And.Some.Contain("umbraco deploy init"));
        Assert.That(Catalog.FindProduct("deploy")!.GetNextSteps(cloud: true), Has.Count.EqualTo(1).And.None.Contain("umbraco deploy init"));
        Assert.That(Catalog.FindProduct("FORMS")!.Packages, Is.EqualTo(new[] { "Umbraco.Forms" }));
        Assert.That(Catalog.FindProduct("forms")!.IncludedWithCloud, Is.True);
        Assert.That(Catalog.FindProduct("forms")!.RequiredByCloud, Is.False);
        Assert.That(Catalog.FindProduct("forms")!.GetPackages(cloud: true), Is.EqualTo(new[] { "Umbraco.Forms" }));
        Assert.That(Catalog.Cloud.VerifiedMajors, Does.Contain(17).And.Contain(18));
    }

    [Test]
    public void Cloud_PlansCloudPackagesDeployAndForms()
    {
        PackagePlan plan = PackagePlan.Create(Catalog, cloud: true, [], References());

        Assert.That(plan.Packages.Select(package => (package.Id, package.Reason)), Is.EqualTo(new[]
        {
            ("Umbraco.Cloud.Cms", "required"),
            ("Umbraco.Cloud.StorageProviders.AzureBlob", "required"),
            ("Umbraco.Deploy.Cloud", "required"),
            ("Umbraco.Forms", "required"),
            ("Umbraco.Forms.Deploy", "integration"),
        }));
        Assert.That(plan.Products.Select(product => product.Key), Is.EqualTo(new[] { "deploy", "forms" }));
    }

    [Test]
    public void Cloud_AddForms_PlansTheSameAsWithout()
    {
        PackagePlan withAdd = PackagePlan.Create(Catalog, cloud: true, ["forms"], References());
        PackagePlan without = PackagePlan.Create(Catalog, cloud: true, [], References());

        Assert.That(withAdd.Packages, Is.EqualTo(without.Packages));
        Assert.That(withAdd.Products, Is.EqualTo(without.Products));
    }

    [Test]
    public void Cloud_ExistingProject_PlansOnlyWhatCloudRequires()
    {
        PackagePlan plan = PackagePlan.Create(Catalog, cloud: true, [], References(), existingProject: true);

        Assert.That(plan.Packages.Select(package => package.Id), Is.EqualTo(new[] { "Umbraco.Cloud.Cms", "Umbraco.Cloud.StorageProviders.AzureBlob", "Umbraco.Deploy.Cloud" }));
        Assert.That(plan.Products.Select(product => product.Key), Is.EqualTo(new[] { "deploy" }));
    }

    [Test]
    public void NotCloud_DeployAndForms_PlansDeployOnPremisesAndTheIntegrationPackage()
    {
        PackagePlan plan = PackagePlan.Create(Catalog, cloud: false, ["deploy", "forms"], References());

        Assert.That(plan.Packages.Select(package => (package.Id, package.Reason)), Is.EqualTo(new[]
        {
            ("Umbraco.Deploy.OnPrem", "--add deploy"),
            ("Umbraco.Forms", "--add forms"),
            ("Umbraco.Forms.Deploy", "integration"),
        }));
        Assert.That(plan.Products.Select(product => product.Key), Is.EqualTo(new[] { "deploy", "forms" }));
    }

    [Test]
    public void NotCloud_PlansOnlyTheSelectedProducts()
    {
        PackagePlan plan = PackagePlan.Create(Catalog, cloud: false, ["forms"], References());

        Assert.That(plan.Packages.Select(package => package.Id), Is.EqualTo(new[] { "Umbraco.Forms" }));
        Assert.That(plan.Products.Select(product => product.Key), Is.EqualTo(new[] { "forms" }));
    }

    [Test]
    public void NotCloud_NoProducts_PlansNothing()
    {
        PackagePlan plan = PackagePlan.Create(Catalog, cloud: false, [], References());

        Assert.That(plan.Packages, Is.Empty);
        Assert.That(plan.Products, Is.Empty);
    }

    [Test]
    public void Cloud_FormsAlreadyReferenced_AddsTheIntegrationPackageAndKeepsForms()
    {
        PackagePlan plan = PackagePlan.Create(Catalog, cloud: true, [], References(("Umbraco.Forms", "17.5.2"), ("umbraco.cloud.cms", "17.0.0")));

        Assert.That(plan.Packages.Single(package => package.Id == "Umbraco.Forms.Deploy").IsReferenced, Is.False);
        Assert.That(plan.Packages.Single(package => package.Id == "Umbraco.Cloud.Cms").ExistingVersion, Is.EqualTo("17.0.0"));
        Assert.That(plan.Packages.Single(package => package.Id == "Umbraco.Forms").ExistingVersion, Is.EqualTo("17.5.2"));
        Assert.That(plan.Products.Select(product => product.Key), Is.EqualTo(new[] { "deploy", "forms" }));
    }

    private static Dictionary<string, string> References(params (string Id, string Version)[] references)
        => references.ToDictionary(reference => reference.Id, reference => reference.Version, StringComparer.OrdinalIgnoreCase);
}
