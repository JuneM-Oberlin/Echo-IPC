using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class OutboxTransparencyTests
{
    [Fact]
    public void Append_peek_and_commit_report_exact_queue_transitions()
    {
        using var directory = new TemporaryDirectory();
        var journal = new TransparencyJournal();
        var outbox = new Outbox(directory.File("outbox.jsonl"), 100, journal);

        outbox.Append("one");
        outbox.Append("two");
        var peeked = outbox.Peek(1);
        var remaining = outbox.Commit(1);

        Assert.Equal(new[] { "one" }, peeked);
        Assert.Equal(1, remaining);
        var events = journal.GetEvents(0, 20).Events;
        var firstAppend = events.First(value => value.Operation == "append");
        Assert.Equal(0, firstAppend.Details.GetProperty("beforeCount").GetInt32());
        Assert.Equal(1, firstAppend.Details.GetProperty("afterCount").GetInt32());
        Assert.Equal(4, firstAppend.Details.GetProperty("afterBytes").GetInt64());
        Assert.Contains(events, value => value.Operation == "peek" && value.Details.GetProperty("returned").GetInt32() == 1);
        Assert.Contains(events, value => value.Operation == "commit" && value.Details.GetProperty("remaining").GetInt32() == 1);
    }

    [Fact]
    public void Oversize_append_is_rejected_and_counted_as_an_eviction()
    {
        using var directory = new TemporaryDirectory();
        var journal = new TransparencyJournal();
        var outbox = new Outbox(directory.File("outbox.jsonl"), 4, journal);

        outbox.Append("1234");

        Assert.Equal(0, outbox.Count());
        Assert.Equal(1, outbox.EvictedTotal);
        var rejected = Assert.Single(journal.GetEvents(0, 20).Events, value => value.Outcome == "rejected");
        Assert.Equal("line_exceeds_max_bytes", rejected.Details.GetProperty("reason").GetString());
    }

    [Fact]
    public void Capacity_pressure_reports_exact_oldest_line_eviction()
    {
        using var directory = new TemporaryDirectory();
        var journal = new TransparencyJournal();
        var outbox = new Outbox(directory.File("outbox.jsonl"), 8, journal);
        outbox.Append("aaa");
        outbox.Append("bbb");

        outbox.Append("ccc");

        Assert.Equal(new[] { "bbb", "ccc" }, outbox.Peek(10));
        Assert.Equal(1, outbox.EvictedTotal);
        var pressure = journal.GetEvents(0, 20).Events.Last(value => value.Operation == "append");
        Assert.Equal(1, pressure.Details.GetProperty("evictedThisOperation").GetInt64());
    }

    [Fact]
    public void Sink_is_invoked_after_the_outbox_file_lock_is_released()
    {
        using var directory = new TemporaryDirectory();
        Outbox? outbox = null;
        var sink = new CallbackSink(() =>
        {
            var countTask = Task.Run(() => outbox!.Count());
            Assert.True(countTask.Wait(TimeSpan.FromSeconds(1)), "Outbox lock was held while publishing transparency.");
        });
        outbox = new Outbox(directory.File("outbox.jsonl"), 100, sink);

        outbox.Append("one");

        Assert.Equal(1, outbox.Count());
    }

    private sealed class CallbackSink(Action callback) : ITransparencySink
    {
        public void Record(TransparencyEventDraft draft) => callback();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"echo-transparency-{Guid.NewGuid():N}");

        public TemporaryDirectory() => Directory.CreateDirectory(_path);

        public string File(string name) => Path.Combine(_path, name);

        public void Dispose() => Directory.Delete(_path, recursive: true);
    }
}
