using CloudImpact.Core;

namespace CloudImpact.UnitTests;

public class ImpactTests
{
    [Fact]
    public void ImpactDerivesServiceAndHopsFromOriginalPath()
    {
        string[] path = ["partner-api", "loan-api", "db-core"];
        var impact = new Impact(path);
        path[0] = "changed";

        Assert.Equal("partner-api", impact.ServiceId);
        Assert.Equal(2, impact.Hops);
        Assert.Equal("db-core", impact.Path[^1]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void AcceptsHopLimits(int hops)
    {
        var path = Enumerable.Range(0, hops + 1).Select(i => $"node-{i}").ToArray();
        Assert.Equal(hops, new Impact(path).Hops);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("a,b,c,d,e,f")]
    [InlineData("a,b,a")]
    [InlineData("a, ,b")]
    public void RejectsInvalidPath(string ids)
    {
        Assert.Throws<ArgumentException>(() => new Impact(ids.Split(',')));
    }
}
