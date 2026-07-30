using System.Text.Json;
using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencyPublisherTests
{
    [Fact]
    public void Throwing_subscriber_does_not_block_other_subscribers_or_escape()
    {
        var failures = new List<Exception>();
        var delivered = 0;
        var publisher = new TransparencyPublisher(failures.Add);
        publisher.Published += _ => throw new InvalidOperationException("subscriber failed");
        publisher.Published += _ => delivered++;

        Exception? exception = null;
        try
        {
            publisher.Publish(Event());
        }
        catch (Exception caught)
        {
            exception = caught;
        }

        Assert.Null(exception);
        Assert.Equal(1, delivered);
        Assert.Single(failures);
        Assert.Equal("subscriber failed", failures[0].Message);
    }

    private static TransparencyEvent Event() => new(
        1, 1, DateTimeOffset.Parse("2026-07-29T12:00:00Z"),
        "ipc", "publish", "active", "ok", null, "published",
        JsonSerializer.SerializeToElement(new { value = 1 }), 11);
}
