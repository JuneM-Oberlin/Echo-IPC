using System.Text.Json;
using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencyProjectorTests
{
    private static readonly string[] RestrictedDetailNames =
    {
        "name", "contentId", "localContentId", "accountId", "uploaderId",
        "fingerprintSha256", "reporter", "sighting", "sightings", "batch",
        "requestBody", "requestBodyRaw", "responseBody", "responseBodyRaw",
        "canonicalRequest", "signature", "nonce", "x", "y", "z", "customize",
        "equipment", "mainHand", "offHand",
    };

    [Fact]
    public void Restricted_event_preserves_envelope_and_safe_state_but_hides_operational_detail()
    {
        var state = new TransparencyExposureState();
        var projector = new TransparencyProjector(state);
        var value = Event(new
        {
            path = "/v1/ingest",
            statusCode = 200,
            durationMilliseconds = 12.5,
            name = "Alice Example",
            contentId = 1234UL,
            reporter = new { territoryId = 777, x = 1f, y = 2f, z = 3f },
            batch = new { sightings = new[] { new { contentId = 1234UL } } },
            requestBodyRaw = "exact-request",
            responseBody = new { accepted = 1 },
            canonicalRequest = "POST\n/v1/ingest",
            signature = "signed-value",
            nonce = "nonce-value",
        });

        var projected = projector.ProjectEvent(value);

        Assert.Equal(value.SchemaVersion, projected.SchemaVersion);
        Assert.Equal(value.Sequence, projected.Sequence);
        Assert.Equal(value.TimestampUtc, projected.TimestampUtc);
        Assert.Equal(value.Category, projected.Category);
        Assert.Equal(value.Operation, projected.Operation);
        Assert.Equal(value.Phase, projected.Phase);
        Assert.Equal(value.Outcome, projected.Outcome);
        Assert.Equal(value.Source, projected.Source);
        Assert.Equal(value.Summary, projected.Summary);
        Assert.Equal(value.DetailBytes, projected.DetailBytes);
        Assert.Equal("/v1/ingest", projected.Details.GetProperty("path").GetString());
        Assert.Equal(200, projected.Details.GetProperty("statusCode").GetInt32());
        Assert.Equal(12.5, projected.Details.GetProperty("durationMilliseconds").GetDouble());
        foreach (var name in new[] { "name", "contentId", "reporter", "batch", "requestBodyRaw", "responseBody", "canonicalRequest", "signature", "nonce" })
        {
            Assert.True(projected.Details.GetProperty(name).GetProperty("restricted").GetBoolean());
        }
    }

    [Fact]
    public void Restricted_event_recursively_matches_the_exact_operational_key_set_without_case_sensitivity()
    {
        var projector = new TransparencyProjector(new TransparencyExposureState());
        var restrictedValues = RestrictedDetailNames
            .Select((name, index) => new KeyValuePair<string, object?>(
                index % 2 == 0 ? name.ToUpperInvariant() : name,
                $"hidden-{index}"))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        var value = Event(new
        {
            safe = "visible",
            displayName = "also-visible",
            items = new object[]
            {
                restrictedValues,
                new Dictionary<string, object?> { ["NaMe"] = "nested-hidden", ["bodyHash"] = "safe-hash" },
            },
        });

        var projected = projector.ProjectEvent(value);
        var items = projected.Details.GetProperty("items");
        var allRestricted = items[0];

        Assert.Equal("visible", projected.Details.GetProperty("safe").GetString());
        Assert.Equal("also-visible", projected.Details.GetProperty("displayName").GetString());
        for (var index = 0; index < RestrictedDetailNames.Length; index++)
        {
            var serializedName = index % 2 == 0
                ? RestrictedDetailNames[index].ToUpperInvariant()
                : RestrictedDetailNames[index];
            Assert.True(allRestricted.GetProperty(serializedName).GetProperty("restricted").GetBoolean());
        }
        Assert.True(items[1].GetProperty("NaMe").GetProperty("restricted").GetBoolean());
        Assert.Equal("safe-hash", items[1].GetProperty("bodyHash").GetString());
    }

    [Fact]
    public void Restricted_snapshot_hides_identity_detail_without_changing_safe_state()
    {
        var projector = new TransparencyProjector(new TransparencyExposureState());
        var value = DetailedSnapshot();

        var projected = projector.ProjectSnapshot(value);

        Assert.Equal("restricted", projected.DiagnosticsMode);
        Assert.Equal(value.SchemaVersion, projected.SchemaVersion);
        Assert.Equal(value.PluginVersion, projected.PluginVersion);
        Assert.Equal(value.Phase, projected.Phase);
        Assert.Equal(value.Capture, projected.Capture);
        Assert.Equal(value.Identity.Registration, projected.Identity.Registration);
        Assert.Equal(value.Identity.Tier, projected.Identity.Tier);
        Assert.Null(projected.Identity.UploaderId);
        Assert.True(projected.Identity.ApiKey.Present);
        Assert.True(projected.Identity.HmacSecret.Present);
        Assert.True(projected.Identity.SessionToken.Present);
        Assert.Null(projected.Identity.ApiKey.FingerprintSha256);
        Assert.Null(projected.Identity.HmacSecret.FingerprintSha256);
        Assert.Null(projected.Identity.SessionToken.FingerprintSha256);
        Assert.Equal(value.Identity.SessionExpiresAt, projected.Identity.SessionExpiresAt);
        Assert.Equal(value.Session, projected.Session);
        Assert.Null(projected.Reporter);
        Assert.Equal(value.TerritoryId, projected.TerritoryId);
        Assert.Equal(value.Outbox, projected.Outbox);
        Assert.Equal(value.Upload, projected.Upload);
        Assert.Equal(value.Journal, projected.Journal);
    }

    [Fact]
    public void Expanded_snapshot_preserves_operational_identity_and_reporter()
    {
        var state = new TransparencyExposureState();
        var projector = new TransparencyProjector(state);
        var value = DetailedSnapshot();
        state.RequestEnable();
        state.ConfirmEnable();

        var projected = projector.ProjectSnapshot(value);

        Assert.Equal("expanded", projected.DiagnosticsMode);
        Assert.Equal(value.Identity, projected.Identity);
        Assert.Equal(value.Reporter, projected.Reporter);
        Assert.Equal(value.Outbox, projected.Outbox);
        Assert.Equal(value.Upload, projected.Upload);
        Assert.Equal(value.Journal, projected.Journal);
    }

    [Fact]
    public void Expanded_mode_reveals_operational_detail_and_disabling_restricts_the_same_event_again()
    {
        var state = new TransparencyExposureState();
        var projector = new TransparencyProjector(state);
        var value = Event(new { name = "Alice Example", contentId = 1234UL });
        state.RequestEnable();
        state.ConfirmEnable();

        var expanded = projector.ProjectEvent(value);
        state.DisableExpanded();
        var restrictedAgain = projector.ProjectEvent(value);

        Assert.Equal("Alice Example", expanded.Details.GetProperty("name").GetString());
        Assert.Equal(1234UL, expanded.Details.GetProperty("contentId").GetUInt64());
        Assert.True(restrictedAgain.Details.GetProperty("name").GetProperty("restricted").GetBoolean());
        Assert.True(restrictedAgain.Details.GetProperty("contentId").GetProperty("restricted").GetBoolean());
    }

    [Fact]
    public void Permanent_secrets_and_one_time_codes_never_appear_in_projected_events()
    {
        var state = new TransparencyExposureState();
        var projector = new TransparencyProjector(state);
        var value = Event(new
        {
            apiKey = "API-SECRET-VALUE",
            hmacSecret = "HMAC-SECRET-VALUE",
            sessionToken = "SESSION-SECRET-VALUE",
            claimCode = "CLAIM-SECRET-VALUE",
            verificationCode = "VERIFY-SECRET-VALUE",
        });

        var restrictedJson = TransparencyJson.Serialize(projector.ProjectEvent(value));
        state.RequestEnable();
        state.ConfirmEnable();
        var expandedJson = TransparencyJson.Serialize(projector.ProjectEvent(value));

        foreach (var secret in new[]
        {
            "API-SECRET-VALUE",
            "HMAC-SECRET-VALUE",
            "SESSION-SECRET-VALUE",
            "CLAIM-SECRET-VALUE",
            "VERIFY-SECRET-VALUE",
        })
        {
            Assert.DoesNotContain(secret, restrictedJson, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, expandedJson, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("requestBodyRaw")]
    [InlineData("responseBodyRaw")]
    public void Expanded_mode_redacts_every_permanent_secret_class_inside_raw_json_bodies(string rawBodyName)
    {
        const string rawBody = """
            {
              "apiKey":"RAW-API-SECRET",
              "hmacSecret":"RAW-HMAC-SECRET",
              "sessionToken":"RAW-SESSION-SECRET",
              "headers":{
                "Authorization":"Bearer RAW-AUTH-SECRET",
                "X-Echo-Session":"RAW-HEADER-SESSION-SECRET"
              },
              "claimCode":"RAW-CLAIM-SECRET",
              "verificationCode":"RAW-VERIFY-SECRET",
              "safe":"visible"
            }
            """;
        var state = new TransparencyExposureState();
        var projector = new TransparencyProjector(state);
        var value = Event(new Dictionary<string, object?> { [rawBodyName] = rawBody });
        state.RequestEnable();
        state.ConfirmEnable();

        var projected = projector.ProjectEvent(value);
        var projectedRawBody = projected.Details.GetProperty(rawBodyName).GetString();

        Assert.NotNull(projectedRawBody);
        foreach (var secret in new[]
        {
            "RAW-API-SECRET",
            "RAW-HMAC-SECRET",
            "RAW-SESSION-SECRET",
            "RAW-AUTH-SECRET",
            "RAW-HEADER-SESSION-SECRET",
            "RAW-CLAIM-SECRET",
            "RAW-VERIFY-SECRET",
        })
        {
            Assert.DoesNotContain(secret, projectedRawBody, StringComparison.Ordinal);
        }

        using var document = JsonDocument.Parse(projectedRawBody);
        var root = document.RootElement;
        AssertReusableRedaction(root.GetProperty("apiKey"));
        AssertReusableRedaction(root.GetProperty("hmacSecret"));
        AssertReusableRedaction(root.GetProperty("sessionToken"));
        AssertReusableRedaction(root.GetProperty("headers").GetProperty("Authorization"));
        AssertReusableRedaction(root.GetProperty("headers").GetProperty("X-Echo-Session"));
        AssertMarkerOnlyRedaction(root.GetProperty("claimCode"));
        AssertMarkerOnlyRedaction(root.GetProperty("verificationCode"));
        Assert.Equal("visible", root.GetProperty("safe").GetString());
    }

    [Theory]
    [InlineData("requestBodyRaw")]
    [InlineData("responseBodyRaw")]
    public void Expanded_mode_preserves_safe_valid_raw_json_exactly(string rawBodyName)
    {
        const string rawBody = "{\n  \"accepted\": 1,\n  \"message\": \"visible\"\n}";
        var state = new TransparencyExposureState();
        var projector = new TransparencyProjector(state);
        var value = Event(new Dictionary<string, object?> { [rawBodyName] = rawBody });
        state.RequestEnable();
        state.ConfirmEnable();

        var projected = projector.ProjectEvent(value);

        Assert.Equal(rawBody, projected.Details.GetProperty(rawBodyName).GetString());
    }

    [Theory]
    [InlineData("requestBodyRaw")]
    [InlineData("responseBodyRaw")]
    public void Expanded_mode_preserves_invalid_raw_body_text_without_substring_redaction(string rawBodyName)
    {
        const string rawBody = "not-json: apiKey=unstructured-value";
        var state = new TransparencyExposureState();
        var projector = new TransparencyProjector(state);
        var value = Event(new Dictionary<string, object?> { [rawBodyName] = rawBody });
        state.RequestEnable();
        state.ConfirmEnable();

        var projected = projector.ProjectEvent(value);

        Assert.Equal(rawBody, projected.Details.GetProperty(rawBodyName).GetString());
    }

    [Fact]
    public void Page_projects_each_event_without_changing_paging_metadata_or_errors()
    {
        var projector = new TransparencyProjector(new TransparencyExposureState());
        var error = new TransparencyRequestError("sample_error", "sample message");
        var value = new TransparencyPage(
            1,
            10,
            20,
            4,
            30,
            new[] { Event(new { name = "Alice Example", path = "/v1/test" }) },
            true,
            error);

        var projected = projector.ProjectPage(value);

        Assert.Equal(value.SchemaVersion, projected.SchemaVersion);
        Assert.Equal(value.AfterSequence, projected.AfterSequence);
        Assert.Equal(value.Limit, projected.Limit);
        Assert.Equal(value.FirstRetainedSequence, projected.FirstRetainedSequence);
        Assert.Equal(value.LastSequence, projected.LastSequence);
        Assert.Equal(value.HasMore, projected.HasMore);
        Assert.Same(error, projected.Error);
        Assert.Single(projected.Events);
        Assert.Equal("/v1/test", projected.Events[0].Details.GetProperty("path").GetString());
        Assert.True(projected.Events[0].Details.GetProperty("name").GetProperty("restricted").GetBoolean());
    }

    [Fact]
    public void Capabilities_report_the_selected_mode_and_exact_restricted_categories()
    {
        var projector = new TransparencyProjector(new TransparencyExposureState());
        var value = TransparencyCapabilities.Create();

        var projected = projector.ProjectCapabilities(value, TransparencyDiagnosticsMode.Expanded);

        Assert.Equal("expanded", projected.DiagnosticsMode);
        Assert.Equal(value.SchemaVersion, projected.SchemaVersion);
        Assert.Same(value.Endpoints, projected.Endpoints);
        Assert.Same(value.Retention, projected.Retention);
        Assert.Same(value.RedactedValues, projected.RedactedValues);
        Assert.Equal(value.Access, projected.Access);
        Assert.Equal(new[]
        {
            "character names and content IDs",
            "uploader ID and credential fingerprints",
            "reporter and character coordinates",
            "complete sightings and ingest batches",
            "parsed or raw request and response bodies",
            "canonical requests, signatures, and nonces",
        }, projected.RestrictedByDefault);
    }

    private static TransparencyEvent Event(object details) => new(
        1,
        42,
        DateTimeOffset.Parse("2026-07-29T12:34:56Z"),
        "http",
        "ingest",
        "active",
        "ok",
        "drain",
        "Ingest request completed.",
        TransparencyJson.ToElement(details),
        987);

    private static void AssertReusableRedaction(JsonElement value)
    {
        Assert.True(value.GetProperty("redacted").GetBoolean());
        Assert.True(value.TryGetProperty("fingerprintSha256", out _));
    }

    private static void AssertMarkerOnlyRedaction(JsonElement value)
    {
        Assert.True(value.GetProperty("redacted").GetBoolean());
        Assert.False(value.TryGetProperty("fingerprintSha256", out _));
    }

    private static TransparencySnapshot DetailedSnapshot() =>
        TransparencySnapshot.Empty("0.8.1") with
        {
            Phase = "active",
            Capture = new TransparencyCaptureSnapshot(true, true, true, true, true),
            Identity = new TransparencyIdentitySnapshot(
                "registered",
                "trusted",
                "uploader-123",
                new CredentialDescriptor(true, "api-fingerprint"),
                new CredentialDescriptor(true, "hmac-fingerprint"),
                new CredentialDescriptor(true, "session-fingerprint"),
                DateTimeOffset.Parse("2026-07-29T20:00:00Z")),
            Session = new SessionSnapshot(true, 15, 4, 3, TimeSpan.FromMinutes(12), 1.25),
            Reporter = new TransparencyReporterSnapshot(777, 1f, 2f, 3f),
            TerritoryId = 777,
            Outbox = new TransparencyOutboxSnapshot(8, 900, 10_000, 2),
            Upload = new TransparencyUploadSnapshot(
                DateTimeOffset.Parse("2026-07-29T19:00:00Z"),
                true,
                false,
                "safe summary",
                new TransparencyBackoffSnapshot(false, DateTimeOffset.Parse("2026-07-29T19:01:00Z"), 2, 1)),
            Journal = new TransparencyJournalStats(1, 12, 12, 2_048, 3, 15),
        };
}
