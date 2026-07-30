using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencyContractTests
{
    [Fact]
    public void Capabilities_describe_the_complete_read_only_versioned_contract()
    {
        var json = TransparencyJson.Serialize(TransparencyCapabilities.Create());

        Assert.Contains("\"schemaVersion\":1", json, StringComparison.Ordinal);
        Assert.Contains("Echo.Transparency.v1.GetCapabilities", json, StringComparison.Ordinal);
        Assert.Contains("Echo.Transparency.v1.GetSnapshot", json, StringComparison.Ordinal);
        Assert.Contains("Echo.Transparency.v1.GetEvents", json, StringComparison.Ordinal);
        Assert.Contains("Echo.Transparency.v1.Event", json, StringComparison.Ordinal);
        Assert.Contains("Echo.Transparency.v1.OpenUi", json, StringComparison.Ordinal);
        Assert.Contains("\"maxEvents\":5000", json, StringComparison.Ordinal);
        Assert.Contains("\"maxDetailBytes\":67108864", json, StringComparison.Ordinal);
        Assert.Contains("\"maxPageSize\":500", json, StringComparison.Ordinal);
        Assert.Equal(7, TransparencyCapabilities.Create().RedactedValues.Count);
    }

    [Fact]
    public void Snapshot_serialization_includes_identity_provenance_without_raw_credentials()
    {
        var snapshot = TransparencySnapshot.Empty("0.8.1") with
        {
            Phase = "active",
            Identity = new TransparencyIdentitySnapshot(
                "registered", "unverified", "uploader-1",
                TransparencyRedactor.DescribeCredential("api-secret"),
                TransparencyRedactor.DescribeCredential("hmac-secret"),
                TransparencyRedactor.DescribeCredential("session-secret"),
                DateTimeOffset.Parse("2026-07-29T20:00:00Z")),
        };

        var json = TransparencyJson.Serialize(snapshot);

        Assert.Contains("\"schemaVersion\":1", json, StringComparison.Ordinal);
        Assert.Contains("uploader-1", json, StringComparison.Ordinal);
        Assert.Contains("unverified", json, StringComparison.Ordinal);
        Assert.DoesNotContain("api-secret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("hmac-secret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("session-secret", json, StringComparison.Ordinal);
    }
}
