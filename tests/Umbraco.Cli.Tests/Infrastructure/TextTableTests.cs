using NUnit.Framework;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
public class TextTableTests
{
    [TestCase(null, "-")]
    [TestCase("  \r\n\t ", "-")]
    [TestCase("Release\r\n1.4", "Release 1.4")]
    [TestCase("\u001b[2Jcleared", "[2Jcleared")]
    [TestCase("a\u0007 \u009b b", "a b")]
    [TestCase("\u001b\u0007", "-")]
    public void Cell_CollapsesWhitespaceAndDropsControlCharacters(string? value, string expected)
        => Assert.That(TextTable.Cell(value), Is.EqualTo(expected));
}
