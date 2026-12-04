using NUnit.Framework;
using Umbraco.Cli.Infrastructure.Output;

namespace Umbraco.Cli.Tests.Infrastructure;

[TestFixture]
public class PercentageProgressTests
{
    [Test]
    public void Report_CallsBackOncePerTenPercentBoundary()
    {
        var boundaries = new List<int>();
        var progress = new PercentageProgress(200, boundaries.Add);

        foreach (long value in new long[] { 0, 19, 20, 25, 39, 60, 60, 200, 250 })
        {
            progress.Report(value);
        }

        Assert.That(boundaries, Is.EqualTo(new[] { 10, 30, 100 }));
    }

    [Test]
    public void Report_NothingToTransfer_ReportsComplete()
    {
        var boundaries = new List<int>();
        var progress = new PercentageProgress(0, boundaries.Add);

        progress.Report(0);

        Assert.That(boundaries, Is.EqualTo(new[] { 100 }));
    }
}
