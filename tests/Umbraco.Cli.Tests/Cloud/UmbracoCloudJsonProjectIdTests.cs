using NUnit.Framework;
using Umbraco.Cli.Cloud;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.Cloud;

[TestFixture]
internal sealed class UmbracoCloudJsonProjectIdTests
{
    [Test]
    public void Find_MissingPath_HintNamesNoOption()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"umbraco-cli-tests-{Guid.NewGuid():N}", UmbracoCloudJsonProjectId.FileName);

        UsageException exception = Assert.Throws<UsageException>(() => UmbracoCloudJsonProjectId.Find(missing))!;

        Assert.That(exception.Message, Is.EqualTo($"'{missing}' doesn't exist."));
        Assert.That(exception.Hint, Is.EqualTo("Check the path to umbraco-cloud.json."));
    }
}
