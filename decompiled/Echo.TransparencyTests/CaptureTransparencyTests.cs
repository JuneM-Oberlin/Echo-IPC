using System.Text.Json;
using Echo.Core;
using Echo.Wire;

namespace Echo.TransparencyTests;

public sealed class CaptureTransparencyTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-07-29T12:00:00Z");

    [Theory]
    [InlineData(17_000_000_000_000_000UL, "Alice Example", 0UL, "content_id_below_minimum")]
    [InlineData(18_014_398_509_481_985UL, "Alice Example", 18_014_398_509_481_985UL, "local_character")]
    [InlineData(18_014_398_509_481_985UL, "NoSpace", 0UL, "invalid_name")]
    public void Validation_rejections_record_the_exact_reason(
        ulong contentId,
        string name,
        ulong localContentId,
        string expectedReason)
    {
        var journal = new TransparencyJournal();
        var engine = new CaptureEngine(TimeSpan.Zero, journal);
        engine.SetFloor(TimeSpan.Zero);

        var result = engine.Process(new[] { Player(contentId, name) }, localContentId, Now);

        Assert.Empty(result);
        var events = journal.GetEvents(0, 20).Events;
        Assert.Equal("candidate", events[0].Operation);
        Assert.Equal("rejected", events[1].Outcome);
        Assert.Equal(expectedReason, events[1].Details.GetProperty("reason").GetString());
    }

    [Fact]
    public void Initial_floor_suppression_is_visible()
    {
        var journal = new TransparencyJournal();
        var engine = new CaptureEngine(transparency: journal);

        var result = engine.Process(new[] { Player() }, 0, Now);

        Assert.Empty(result);
        var decision = journal.GetEvents(0, 20).Events.Single(value => value.Operation == "deduplicate");
        Assert.Equal("initial_floor", decision.Details.GetProperty("reason").GetString());
    }

    [Fact]
    public void Floor_and_cadence_suppression_are_distinguishable()
    {
        var floorJournal = new TransparencyJournal();
        var floorEngine = new CaptureEngine(TimeSpan.FromMinutes(1), floorJournal);
		Assert.Empty(floorEngine.Process(new[] { Player() }, 0, Now));
		var changed = Player() with { JobId = 20 };
		Assert.Single(floorEngine.Process(new[] { changed }, 0, Now.AddSeconds(11)));
		Assert.Empty(floorEngine.Process(new[] { changed }, 0, Now.AddSeconds(15)));

        var cadenceJournal = new TransparencyJournal();
        var cadenceEngine = new CaptureEngine(TimeSpan.FromMinutes(1), cadenceJournal);
        cadenceEngine.SetFloor(TimeSpan.Zero);
        Assert.Single(cadenceEngine.Process(new[] { Player() }, 0, Now));
        Assert.Empty(cadenceEngine.Process(new[] { Player() }, 0, Now.AddSeconds(20)));

        Assert.Contains(floorJournal.GetEvents(0, 20).Events,
            value => value.Operation == "deduplicate" && value.Details.GetProperty("reason").GetString() == "floor");
        Assert.Contains(cadenceJournal.GetEvents(0, 20).Events,
            value => value.Operation == "deduplicate" && value.Details.GetProperty("reason").GetString() == "cadence");
    }

    [Fact]
    public void Accepted_event_preserves_the_exact_emitted_sighting_and_reporter()
    {
        var journal = new TransparencyJournal();
        var engine = new CaptureEngine(TimeSpan.Zero, journal);
        engine.SetFloor(TimeSpan.Zero);
        var reporter = new ReporterSelf(777, 1.25f, -2.5f, 3.75f);

        var sighting = Assert.Single(engine.Process(new[] { Player() }, 0, Now, reporter));
        var accepted = journal.GetEvents(0, 20).Events.Single(value => value.Operation == "accept");
        var recorded = accepted.Details.GetProperty("sighting").Deserialize<Sighting>(WireJson.Options);

        Assert.Equal(sighting, recorded);
        Assert.Equal("object-table", accepted.Source);
        Assert.Equal(1.25f, recorded?.Reporter?.X);
    }

    [Fact]
    public void Instrumentation_does_not_change_capture_output()
    {
        var plain = new CaptureEngine(TimeSpan.Zero, TransparencySink.None);
        var observed = new CaptureEngine(TimeSpan.Zero, new TransparencyJournal());
        plain.SetFloor(TimeSpan.Zero);
        observed.SetFloor(TimeSpan.Zero);

        var expected = plain.Process(new[] { Player() }, 0, Now, new ReporterSelf(1, 2, 3, 4));
        var actual = observed.Process(new[] { Player() }, 0, Now, new ReporterSelf(1, 2, 3, 4));

        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(expected, WireJson.Options),
            System.Text.Json.JsonSerializer.Serialize(actual, WireJson.Options));
    }

    private static CapturedPlayer Player(
        ulong contentId = 18_014_398_509_481_985UL,
        string name = "Alice Example") => new(
        contentId,
        name,
        21,
        21,
        777,
        10.5f,
        20.5f,
        30.5f,
        19,
        90,
        "ECHO",
        new byte[] { 1, 2, 3 },
        "object-table");
}
