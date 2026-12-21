using System.Text.Json;
using NUnit.Framework;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
public class YamlWriterTests
{
    [Test]
    public void Object_WritesKeysInOrder()
        => Assert.That(Write("""{"a":"x","b":1,"c":true,"d":false,"e":null,"f":-1.5}"""), Is.EqualTo("a: x\nb: 1\nc: true\nd: false\ne: null\nf: -1.5\n"));

    [Test]
    public void NestedObject_IsIndented()
        => Assert.That(Write("""{"slot":{"name":"warmup","deployment":{"state":"WarmingUp"}},"after":1}"""), Is.EqualTo("slot:\n  name: warmup\n  deployment:\n    state: WarmingUp\nafter: 1\n"));

    [Test]
    public void ArrayOfObjects_StartsEachItemWithADash()
        => Assert.That(Write("""{"items":[{"a":"x","b":"w"},{"a":"z"}]}"""), Is.EqualTo("items:\n- a: x\n  b: w\n- a: z\n"));

    [Test]
    public void ArrayOfObjects_WithNestedValues_IndentsUnderTheItem()
        => Assert.That(
            Write("""{"items":[{"alias":"dev","last":{"id":"d-1"},"tags":["a","b"]}]}"""),
            Is.EqualTo("items:\n- alias: dev\n  last:\n    id: d-1\n  tags:\n  - a\n  - b\n"));

    [Test]
    public void ArrayOfScalars()
        => Assert.That(Write("""{"files":["a.cs","b.cs"]}"""), Is.EqualTo("files:\n- a.cs\n- b.cs\n"));

    [Test]
    public void NestedArrays()
        => Assert.That(Write("""[[1,2],[]]"""), Is.EqualTo("- - 1\n  - 2\n- []\n"));

    [Test]
    public void EmptyContainers()
    {
        Assert.That(Write("""{"a":[],"b":{}}"""), Is.EqualTo("a: []\nb: {}\n"));
        Assert.That(Write("[]"), Is.EqualTo("[]\n"));
        Assert.That(Write("{}"), Is.EqualTo("{}\n"));
        Assert.That(Write("""[{}]"""), Is.EqualTo("- {}\n"));
    }

    [Test]
    public void RootScalar()
        => Assert.That(Write("\"live\""), Is.EqualTo("live\n"));

    [TestCase("true")]
    [TestCase("False")]
    [TestCase("no")]
    [TestCase("YES")]
    [TestCase("y")]
    [TestCase("N")]
    [TestCase("on")]
    [TestCase("off")]
    [TestCase("null")]
    [TestCase("Null")]
    [TestCase("~")]
    [TestCase("1")]
    [TestCase("1.5")]
    [TestCase("-2")]
    [TestCase("+2")]
    [TestCase("0x1F")]
    [TestCase("0o17")]
    [TestCase("1e3")]
    [TestCase(".5")]
    [TestCase(".inf")]
    [TestCase("-.Inf")]
    [TestCase(".nan")]
    [TestCase("1_000")]
    [TestCase("12:30")]
    [TestCase("2026-12-21")]
    [TestCase("2026-12-21T10:00:00+00:00")]
    public void String_ThatLooksLikeAnotherType_IsQuoted(string value)
        => Assert.That(Write(JsonSerializer.Serialize(new Dictionary<string, string> { ["value"] = value })), Is.EqualTo($"value: \"{value}\"\n"));

    [TestCase("", "\"\"")]
    [TestCase(" lead", "\" lead\"")]
    [TestCase("trail ", "\"trail \"")]
    [TestCase("-x", "\"-x\"")]
    [TestCase("- x", "\"- x\"")]
    [TestCase("?x", "\"?x\"")]
    [TestCase(":x", "\":x\"")]
    [TestCase(",x", "\",x\"")]
    [TestCase("*a", "\"*a\"")]
    [TestCase("&a", "\"&a\"")]
    [TestCase("!a", "\"!a\"")]
    [TestCase("#a", "\"#a\"")]
    [TestCase("@a", "\"@a\"")]
    [TestCase("`a", "\"`a\"")]
    [TestCase("|a", "\"|a\"")]
    [TestCase(">a", "\">a\"")]
    [TestCase("%a", "\"%a\"")]
    [TestCase("'a", "\"'a\"")]
    [TestCase("\"a", "\"\\\"a\"")]
    [TestCase("{a}", "\"{a}\"")]
    [TestCase("[a]", "\"[a]\"")]
    [TestCase("a: b", "\"a: b\"")]
    [TestCase("a:", "\"a:\"")]
    [TestCase("a #b", "\"a #b\"")]
    [TestCase("a, b", "\"a, b\"")]
    [TestCase("a\tb", "\"a\\tb\"")]
    [TestCase("a\u0001b", "\"a\\u0001b\"")]
    [TestCase("a\rb", "\"a\\rb\"")]
    [TestCase("caf\u00e9", "\"caf\\u00E9\"")]
    [TestCase("S\u00f8g", "\"S\\u00F8g\"")]
    [TestCase("deploy \U0001F680 done", "\"deploy \\U0001F680 done\"")]
    [TestCase("a\u007fb", "\"a\\u007Fb\"")]
    [TestCase("a\u2028b", "\"a\\u2028b\"")]
    public void String_WithIndicatorsSpacesOrOtherCharacters_IsQuoted(string value, string expected)
        => Assert.That(Write(JsonSerializer.Serialize(new Dictionary<string, string> { ["value"] = value })), Is.EqualTo($"value: {expected}\n"));

    [TestCase("live")]
    [TestCase("https://example.com/a?b=c&d=e")]
    [TestCase("d0000000-0000-0000-0000-000000000001")]
    [TestCase("Umbraco.Cms 17.0.0")]
    [TestCase("src/MySite/MySite.csproj")]
    [TestCase(@"C:\Work\MySite")]
    [TestCase("not-configured")]
    [TestCase("AwaitingSwap")]
    [TestCase("a-1 (expires soon)")]
    [TestCase("e0000000-0000-0000-0000-000000000003")]
    [TestCase("00000000-0000-0000-0000-000000000001")]
    [TestCase("17.0.0")]
    [TestCase("a\\b")]
    [TestCase(".git")]
    public void PlainString_IsNotQuoted(string value)
        => Assert.That(Write(JsonSerializer.Serialize(new Dictionary<string, string> { ["value"] = value })), Is.EqualTo($"value: {value}\n"));

    [Test]
    public void Key_IsQuotedLikeAValue()
        => Assert.That(Write("""{"true":1,"a b":2,"":3}"""), Is.EqualTo("\"true\": 1\na b: 2\n\"\": 3\n"));

    [Test]
    public void MultiLineString_EndingInANewline_IsALiteralBlock()
        => Assert.That(Write("""{"content":"a:\n  b\n","next":1}"""), Is.EqualTo("content: |\n  a:\n    b\nnext: 1\n"));

    [Test]
    public void MultiLineString_WithoutATrailingNewline_StripsIt()
        => Assert.That(Write("""{"log":"one\ntwo"}"""), Is.EqualTo("log: |-\n  one\n  two\n"));

    [Test]
    public void MultiLineString_WithSeveralTrailingNewlines_KeepsThem()
        => Assert.That(Write("""{"log":"one\n\n"}"""), Is.EqualTo("log: |+\n  one\n\n"));

    [Test]
    public void MultiLineString_WithEmptyAndIndentedLines_KeepsThem()
        => Assert.That(Write("""{"log":"one\n\n  two\n\tthree"}"""), Is.EqualTo("log: |-\n  one\n\n    two\n  \tthree\n"));

    [Test]
    public void MultiLineString_InAnArrayItem_IsIndentedUnderItsKey()
        => Assert.That(Write("""{"items":[{"a":"x","log":"one\ntwo\n"}]}"""), Is.EqualTo("items:\n- a: x\n  log: |\n    one\n    two\n"));

    [Test]
    public void MultiLineString_AsAnArrayItem()
        => Assert.That(Write("""["one\ntwo"]"""), Is.EqualTo("- |-\n  one\n  two\n"));

    [TestCase(" a\nb", "\" a\\nb\"")]
    [TestCase("\na", "\"\\na\"")]
    [TestCase("a\r\nb", "\"a\\r\\nb\"")]
    [TestCase("a\nb\u0001", "\"a\\nb\\u0001\"")]
    [TestCase("S\u00f8g\nb", "\"S\\u00F8g\\nb\"")]
    public void MultiLineString_ThatABlockCantHold_IsQuoted(string value, string expected)
        => Assert.That(Write(JsonSerializer.Serialize(new Dictionary<string, string> { ["value"] = value })), Is.EqualTo($"value: {expected}\n"));

    private static string Write(string json)
    {
        using var document = JsonDocument.Parse(json);
        return YamlWriter.Write(document.RootElement);
    }
}
