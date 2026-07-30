using System.Text.Json;
using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencyJournalTests
{
    [Fact]
    public void Concurrent_writers_receive_unique_monotonic_sequences()
    {
        var journal = new TransparencyJournal();

        Parallel.For(0, 1_000, i => journal.Record(Draft(i)));

        var first = journal.GetEvents(0, 500);
        var second = journal.GetEvents(500, 500);
        var sequences = first.Events.Concat(second.Events).Select(value => value.Sequence).ToArray();
        Assert.Equal(Enumerable.Range(1, 1_000).Select(value => (long)value), sequences);
        Assert.Equal(1_000, journal.SnapshotStats().LastAssignedSequence);
    }

    [Fact]
    public void Event_limit_evicts_only_the_oldest_event_and_counts_it()
    {
        var journal = new TransparencyJournal(maxEvents: 5_000);
        for (var i = 0; i < 5_001; i++)
        {
            journal.Record(Draft(i));
        }

        var stats = journal.SnapshotStats();
        Assert.Equal(2, stats.FirstSequence);
        Assert.Equal(5_001, stats.LastSequence);
        Assert.Equal(5_000, stats.RetainedCount);
        Assert.Equal(1, stats.EvictedEvents);
    }

    [Fact]
    public void Byte_limit_evicts_whole_oldest_events_until_within_budget()
    {
        var journal = new TransparencyJournal(maxEvents: 100, maxDetailBytes: 10);
        for (var i = 0; i < 6; i++)
        {
            journal.Record(new TransparencyEventDraft(
                "capture", "candidate", "active", "observed", null, $"event {i}",
                JsonSerializer.SerializeToElement(new { })));
        }

        var stats = journal.SnapshotStats();
        Assert.Equal(5, stats.RetainedCount);
        Assert.Equal(10, stats.RetainedBytes);
        Assert.Equal(1, stats.EvictedEvents);
        Assert.Equal(2, stats.FirstSequence);
    }

    [Fact]
    public void Paging_returns_only_events_after_the_cursor_with_metadata()
    {
        var journal = new TransparencyJournal();
        for (var i = 0; i < 15; i++)
        {
            journal.Record(Draft(i));
        }

        var page = journal.GetEvents(10, 2);

        Assert.Null(page.Error);
        Assert.Equal(10, page.AfterSequence);
        Assert.Equal(2, page.Limit);
        Assert.Equal(new long[] { 11, 12 }, page.Events.Select(value => value.Sequence));
        Assert.True(page.HasMore);
        Assert.Equal(1, page.FirstRetainedSequence);
        Assert.Equal(15, page.LastSequence);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(501, 500)]
    public void Paging_clamps_limit_to_the_public_range(int requested, int expected)
    {
        var journal = new TransparencyJournal();
        journal.Record(Draft(1));

        var page = journal.GetEvents(0, requested);

        Assert.Null(page.Error);
        Assert.Equal(expected, page.Limit);
    }

    [Fact]
    public void Negative_cursor_returns_an_explicit_error_without_events()
    {
        var journal = new TransparencyJournal();
        journal.Record(Draft(1));

        var page = journal.GetEvents(-1, 20);

        Assert.Equal("invalid_after_sequence", page.Error?.Code);
        Assert.Empty(page.Events);
    }

    [Fact]
    public void Clear_reports_removed_events_without_resetting_sequence_or_evictions()
    {
        var journal = new TransparencyJournal(maxEvents: 2);
        journal.Record(Draft(1));
        journal.Record(Draft(2));
        journal.Record(Draft(3));

        var removed = journal.Clear();
        var stats = journal.SnapshotStats();

        Assert.Equal(2, removed);
        Assert.Equal(0, stats.RetainedCount);
        Assert.Equal(3, stats.LastAssignedSequence);
        Assert.Equal(1, stats.EvictedEvents);
    }

    private static TransparencyEventDraft Draft(int value) => new(
        "lifecycle", "test", "active", "ok", null, $"event {value}",
        JsonSerializer.SerializeToElement(new { value }));
}
