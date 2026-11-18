using NUnit.Framework;
using Umbraco.Cli.Cloud.Init;

namespace Umbraco.Cli.Tests.Cloud.Init;

[TestFixture]
internal class ForwardedTemplateOptionsTests
{
    [TestCase("--nme", "--nme")]
    [TestCase("--client-secret=hunter2", "--client-secret")]
    [TestCase("--client-secret:hunter2", "--client-secret")]
    [TestCase("-pHunter2", null)]
    [TestCase("-p", null)]
    [TestCase("--AbC9_x", null)]
    [TestCase("-AbC9_x", null)]
    [TestCase("hunter2", null)]
    public void GetSafeName_OnlyNamesLowercaseLongOptions(string token, string? expected)
    {
        Assert.That(ForwardedTemplateOptions.GetSafeName(token), Is.EqualTo(expected));
    }

    [Test]
    public void GetSafeName_NamesOfAtMost40Characters()
    {
        string forty = "--" + new string('a', 38);
        string fortyOne = "--" + new string('a', 39);

        Assert.That(ForwardedTemplateOptions.GetSafeName(forty), Is.EqualTo(forty));
        Assert.That(ForwardedTemplateOptions.GetSafeName(fortyOne), Is.Null);
    }
}
