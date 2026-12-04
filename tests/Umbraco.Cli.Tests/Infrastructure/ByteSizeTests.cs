using NUnit.Framework;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
public class ByteSizeTests
{
    [TestCase(0L, "0 B")]
    [TestCase(1023L, "1023 B")]
    [TestCase(1024L, "1.0 KB")]
    [TestCase(1536L, "1.5 KB")]
    [TestCase(1024L * 1024, "1.0 MB")]
    [TestCase(1024L * 1024 * 1024, "1.0 GB")]
    [TestCase(1024L * 1024 * 1024 * 1024, "1024.0 GB")]
    public void Format_UsesTheLargestUnitUpToGigabytes(long bytes, string expected)
        => Assert.That(ByteSize.Format(bytes), Is.EqualTo(expected));
}
