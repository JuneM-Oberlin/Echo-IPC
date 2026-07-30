using System.Text.Json;
using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencyViewStateTests
{
    [Fact]
    public void Pause_freezes_the_visible_sequence_while_recording_continues()
    {
        var journal = new TransparencyJournal();
        journal.Record(Draft(1, "capture", "object-table", "accepted", "Alice Example"));
        var state = new TransparencyViewState();
        state.SetPaused(true, journal.SnapshotStats());
        journal.Record(Draft(2, "http", null, "ok", "upload"));

        var visible = state.Filter(ReadAll(journal));

        Assert.Single(visible);
        Assert.Equal(1, visible[0].Sequence);
        Assert.Equal(2, journal.SnapshotStats().RetainedCount);
    }

    [Fact]
    public void Filters_match_search_category_source_and_outcome_case_insensitively()
    {
        var journal = new TransparencyJournal();
        journal.Record(Draft(1, "capture", "object-table", "accepted", "Alice Example"));
        journal.Record(Draft(2, "capture", "social", "rejected", "Bob Example"));
        journal.Record(Draft(3, "http", null, "ok", "Alice upload"));
        var state = new TransparencyViewState
        {
            Search = "ALICE",
            Category = "capture",
            Source = "OBJECT-TABLE",
            Outcome = "ACCEPTED",
        };

        var visible = state.Filter(ReadAll(journal));

        var match = Assert.Single(visible);
        Assert.Equal(1, match.Sequence);
    }

    private static IReadOnlyList<TransparencyEvent> ReadAll(TransparencyJournal journal)
    {
        var events = new List<TransparencyEvent>();
        long cursor = 0;
        while (true)
        {
            var page = journal.GetEvents(cursor, 500);
            events.AddRange(page.Events);
            if (!page.HasMore || page.Events.Count == 0)
            {
                return events;
            }
            cursor = page.Events[^1].Sequence;
        }
    }

    private static TransparencyEventDraft Draft(int value, string category, string? source, string outcome, string summary) => new(
        category,
        "operation",
        "active",
        outcome,
        source,
        summary,
        JsonSerializer.SerializeToElement(new { value }));
}
