using NUnit.Framework;
using Umbraco.Cli.Infrastructure;
using Umbraco.Cli.New;

namespace Umbraco.Cli.Tests.New;

[TestFixture]
public class ProductCatalogTests
{
    private static readonly ProductCatalog Catalog = ProductCatalog.LoadEmbedded();

    [Test]
    public void ValidateAddKeys_Deploy_IsIncludedWithCloud()
    {
        UsageException exception = Assert.Throws<UsageException>(() => Catalog.ValidateAddKeys(["deploy"]))!;

        Assert.That(exception.Message, Does.Contain("included with Umbraco Cloud"));
        Assert.That(exception.Message, Is.EqualTo("'deploy' is included with Umbraco Cloud and can't be added."));
        Assert.That(exception.Hint, Is.EqualTo("Use --cloud to create an Umbraco Cloud project, which includes Umbraco Deploy."));
    }

    [Test]
    public void ValidateAddKeys_IsCaseInsensitive()
    {
        Assert.DoesNotThrow(() => Catalog.ValidateAddKeys(["FORMS"]));

        UsageException exception = Assert.Throws<UsageException>(() => Catalog.ValidateAddKeys(["Deploy"]))!;
        Assert.That(exception.Message, Does.Contain("included with Umbraco Cloud"));
    }

    [Test]
    public void ValidateAddKeys_UnknownKey_ListsTheAddableProducts()
    {
        UsageException exception = Assert.Throws<UsageException>(() => Catalog.ValidateAddKeys(["commerce"]))!;

        Assert.That(exception.Message, Is.EqualTo("'commerce' is not a Product that can be added."));
        Assert.That(exception.Hint, Is.EqualTo("Use --add with one of: forms."));
    }

    [Test]
    public void GetAddable_IsForms()
        => Assert.That(Catalog.GetAddable().Select(product => product.Key), Is.EqualTo(new[] { "forms" }));
}
