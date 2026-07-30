using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencySnapshotCacheTests
{
    [Fact]
    public void Cache_returns_the_last_complete_immutable_snapshot()
    {
        var cache = new TransparencySnapshotCache("0.8.1");
        var updated = TransparencySnapshot.Empty("0.8.1") with
        {
            Phase = "active",
            TerritoryId = 777,
        };

        cache.Update(updated);

        Assert.Same(updated, cache.Read());
        Assert.Equal("active", cache.Read().Phase);
        Assert.Equal(777, cache.Read().TerritoryId);
    }
}
