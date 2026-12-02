using NUnit.Framework;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.New;

namespace Umbraco.Cli.Tests.New;

[TestFixture]
public class ProductCatalogTests
{
    private static readonly ProductCatalog Catalog = ProductCatalog.LoadEmbedded();

    [Test]
    public void ValidateAddKeys_IsCaseInsensitive()
        => Assert.DoesNotThrow(() => Catalog.ValidateAddKeys(["FORMS", "Deploy"]));

    [Test]
    public void ValidateAddKeys_UnknownKey_ListsTheProducts()
    {
        UsageException exception = Assert.Throws<UsageException>(() => Catalog.ValidateAddKeys(["commerce"]))!;

        Assert.That(exception.Message, Is.EqualTo("'commerce' is not a Product that can be added."));
        Assert.That(exception.Hint, Is.EqualTo("Use --add with one of: deploy, forms."));
    }

    [Test]
    public void GetAddable_WithoutCloud_IsDeployAndForms()
        => Assert.That(Catalog.GetAddable(cloud: false).Select(product => product.Key), Is.EqualTo(new[] { "deploy", "forms" }));

    [Test]
    public void GetAddable_WithCloud_IsEmpty_AsCloudIncludesDeployAndForms()
        => Assert.That(Catalog.GetAddable(cloud: true), Is.Empty);

    [Test]
    public void GetAddable_ExistingCloudProject_IsForms()
        => Assert.That(Catalog.GetAddable(cloud: true, existingProject: true).Select(product => product.Key), Is.EqualTo(new[] { "forms" }));
}
