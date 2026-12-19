using CloudImpact.Core;

namespace CloudImpact.UnitTests;

public class ImpactSelectorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DbCoreReturnsThreeServicesRegardlessOfInputOrder(bool reverse)
    {
        Impact[] paths =
        [
            new(["partner-api", "payout-api", "db-core"]),
            new(["payout-api", "db-core"]),
            new(["partner-api", "loan-api", "db-core"]),
            new(["loan-api", "db-core"])
        ];

        var result = ImpactSelector.Select(reverse ? paths.Reverse() : paths);

        Assert.Collection(result,
            first => Assert.Equal("loan-api", first.ServiceId),
            second => Assert.Equal("payout-api", second.ServiceId),
            third => Assert.Equal(new[] { "partner-api", "loan-api", "db-core" }, third.Path));
    }

    [Fact]
    public void ShorterPathWinsEvenWhenItSortsLater()
    {
        var result = ImpactSelector.Select([
            new(["api", "a", "db"]), new(["api", "db"]), new(["api", "a", "db"])
        ]);
        Assert.Equal(1, Assert.Single(result).Hops);
    }

    [Fact]
    public void TieUsesFirstDifferingIdAfterSharedPrefix()
    {
        var result = ImpactSelector.Select([
            new(["api", "gateway", "a-1", "db"]),
            new(["api", "gateway", "a", "db"])
        ]);
        Assert.Equal("a", Assert.Single(result).Path[2]);
    }

    [Fact]
    public void NoCandidatesReturnsEmptyList()
    {
        Assert.Empty(ImpactSelector.Select([]));
    }
}
