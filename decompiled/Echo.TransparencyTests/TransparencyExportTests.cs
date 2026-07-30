using System.Text.Json;
using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencyExportTests
{
    [Fact]
    public void ToJsonLines_exports_every_retained_event_in_sequence_order()
    {
        var journal = new TransparencyJournal();
        journal.Record(Draft("first"));
        journal.Record(Draft("second"));
        var projector = new TransparencyProjector(new TransparencyExposureState());

        var lines = TransparencyExport.ToJsonLines(journal, projector, TransparencyDiagnosticsMode.Restricted)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        Assert.Equal(1, JsonDocument.Parse(lines[0]).RootElement.GetProperty("sequence").GetInt64());
        Assert.Equal(2, JsonDocument.Parse(lines[1]).RootElement.GetProperty("sequence").GetInt64());
    }

    [Fact]
    public void ToJsonLines_uses_the_explicit_mode_and_never_exports_permanent_secrets()
    {
        var journal = new TransparencyJournal();
        journal.Record(new TransparencyEventDraft(
            "capture",
            "candidate",
            "active",
            "observed",
            "object-table",
            "candidate",
            TransparencyJson.ToElement(new
            {
                name = "Alice Example",
                contentId = 1234UL,
                apiKey = "EXPORT-API-SECRET",
                path = "/v1/ingest",
            })));
        var projector = new TransparencyProjector(new TransparencyExposureState());

        var restricted = TransparencyExport.ToJsonLines(
            journal,
            projector,
            TransparencyDiagnosticsMode.Restricted);
        var expanded = TransparencyExport.ToJsonLines(
            journal,
            projector,
            TransparencyDiagnosticsMode.Expanded);

        using var restrictedDocument = JsonDocument.Parse(restricted.Trim());
        using var expandedDocument = JsonDocument.Parse(expanded.Trim());
        var restrictedDetails = restrictedDocument.RootElement.GetProperty("details");
        var expandedDetails = expandedDocument.RootElement.GetProperty("details");
        Assert.True(restrictedDetails.GetProperty("name").GetProperty("restricted").GetBoolean());
        Assert.True(restrictedDetails.GetProperty("contentId").GetProperty("restricted").GetBoolean());
        Assert.Equal("Alice Example", expandedDetails.GetProperty("name").GetString());
        Assert.Equal(1234UL, expandedDetails.GetProperty("contentId").GetUInt64());
        Assert.Equal("/v1/ingest", restrictedDetails.GetProperty("path").GetString());
        Assert.Equal("/v1/ingest", expandedDetails.GetProperty("path").GetString());
        Assert.DoesNotContain("EXPORT-API-SECRET", restricted, StringComparison.Ordinal);
        Assert.DoesNotContain("EXPORT-API-SECRET", expanded, StringComparison.Ordinal);
    }

    private static TransparencyEventDraft Draft(string summary) => new(
        "capture",
        "accept",
        "active",
        "accepted",
        "object-table",
        summary,
        TransparencyJson.ToElement(new { summary }));
}
