using NUnit.Framework;
using Umbraco.Cli.Infrastructure;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
internal class OptionTokensTests
{
    [TestCase("--development-mode", "--development-mode")]
    [TestCase("--development-mode=BackofficeDevelopment", "--development-mode")]
    [TestCase("-dm:BackofficeDevelopment", "-dm")]
    [TestCase("--a=b:c", "--a")]
    [TestCase("hunter2", "hunter2")]
    public void GetName_CutsAtTheFirstSeparator(string token, string expected)
    {
        Assert.That(OptionTokens.GetName(token), Is.EqualTo(expected));
    }

    [TestCase("--nme", "--nme")]
    [TestCase("--client-secret=hunter2", "--client-secret")]
    [TestCase("--client-secret:hunter2", "--client-secret")]
    [TestCase("-pHunter2", null)]
    [TestCase("-p", null)]
    [TestCase("--AbC9_x", null)]
    [TestCase("-AbC9_x", null)]
    [TestCase("hunter2", null)]
    [TestCase("--abc\n", null)]
    public void GetSafeName_OnlyNamesLowercaseLongOptions(string token, string? expected)
    {
        Assert.That(OptionTokens.GetSafeName(token), Is.EqualTo(expected));
    }

    [Test]
    public void GetSafeName_NamesOfAtMost40Characters()
    {
        string forty = "--" + new string('a', 38);
        string fortyOne = "--" + new string('a', 39);

        Assert.That(OptionTokens.GetSafeName(forty), Is.EqualTo(forty));
        Assert.That(OptionTokens.GetSafeName(fortyOne), Is.Null);
    }
}
