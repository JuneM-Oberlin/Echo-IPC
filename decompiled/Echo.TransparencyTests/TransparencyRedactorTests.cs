using System.Text.Json;
using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencyRedactorTests
{
    [Fact]
    public void Recursive_redaction_removes_secrets_from_nested_objects_and_arrays()
    {
        const string json = """
            {
              "apiKey":"api-secret",
              "nested":{"hmacSecretBase64":"hmac-secret"},
              "items":[{"sessionToken":"session-secret"},{"token":"token-secret"}],
              "Authorization":"Bearer auth-secret",
              "safe":"visible"
            }
            """;

        var redacted = TransparencyRedactor.RedactJson(json).GetRawText();

        Assert.DoesNotContain("api-secret", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("hmac-secret", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("session-secret", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("token-secret", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("auth-secret", redacted, StringComparison.Ordinal);
        Assert.Contains("\"safe\":\"visible\"", redacted, StringComparison.Ordinal);
        Assert.Equal(5, CountRedactedMarkers(redacted));
    }

    [Fact]
    public void Header_redaction_keeps_request_provenance_but_removes_reusable_auth()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["X-Echo-KeyId"] = "uploader-1",
            ["X-Echo-Timestamp"] = "1770000000",
            ["X-Echo-Nonce"] = "nonce-1",
            ["X-Echo-Signature"] = "request-signature",
            ["Authorization"] = "Bearer auth-secret",
            ["X-Echo-Session"] = "session-secret",
        };

        var redacted = TransparencyRedactor.RedactHeaders(headers).GetRawText();

        Assert.Contains("uploader-1", redacted, StringComparison.Ordinal);
        Assert.Contains("nonce-1", redacted, StringComparison.Ordinal);
        Assert.Contains("request-signature", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("auth-secret", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("session-secret", redacted, StringComparison.Ordinal);
        Assert.Equal(2, CountRedactedMarkers(redacted));
    }

    [Fact]
    public void Credential_description_exposes_only_presence_and_sha256_fingerprint()
    {
        var missing = TransparencyRedactor.DescribeCredential(null);
        var present = TransparencyRedactor.DescribeCredential("secret-value");

        Assert.False(missing.Present);
        Assert.Null(missing.FingerprintSha256);
        Assert.True(present.Present);
        Assert.Equal("31160254d1297393d2ad00e1c01851aec834361e02c524b89fe06aff2879ce6a", present.FingerprintSha256);
        Assert.DoesNotContain("secret-value", TransparencyJson.Serialize(present), StringComparison.Ordinal);
    }

    [Fact]
    public void Claim_and_verification_codes_are_redacted_without_fingerprints()
    {
        var redacted = TransparencyRedactor.RedactJson(
            "{\"claimCode\":\"CLAIM-123\",\"verificationCode\":\"VERIFY-456\"}");

        foreach (var name in new[] { "claimCode", "verificationCode" })
        {
            var value = redacted.GetProperty(name);
            Assert.True(value.GetProperty("redacted").GetBoolean());
            Assert.False(value.TryGetProperty("fingerprintSha256", out _));
        }
    }

    private static int CountRedactedMarkers(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Count(document.RootElement);

        static int Count(JsonElement element)
        {
            var total = element.ValueKind == JsonValueKind.Object
                && element.TryGetProperty("redacted", out var marker)
                && marker.GetBoolean() ? 1 : 0;
            if (element.ValueKind == JsonValueKind.Object)
            {
                total += element.EnumerateObject().Sum(property => Count(property.Value));
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                total += element.EnumerateArray().Sum(Count);
            }
            return total;
        }
    }
}
