using System;
using System.Collections.Generic;
using Echo.Wire;

namespace Echo.Core;

public sealed record TransparencyEndpoint(string Name, string Kind, string Input, string Output);

public sealed record TransparencyRetention(int MaxEvents, long MaxDetailBytes, int MaxPageSize);

public sealed record TransparencyCapabilities(
    int SchemaVersion,
    IReadOnlyList<TransparencyEndpoint> Endpoints,
    TransparencyRetention Retention,
    IReadOnlyList<string> RedactedValues,
    string Access)
{
    public string DiagnosticsMode { get; init; } = "restricted";

    public IReadOnlyList<string> RestrictedByDefault { get; init; } = new[]
    {
        "character names and content IDs",
        "uploader ID and credential fingerprints",
        "reporter and character coordinates",
        "complete sightings and ingest batches",
        "parsed or raw request and response bodies",
        "canonical requests, signatures, and nonces",
    };

    public static TransparencyCapabilities Create() => new(
        TransparencyJournal.SchemaVersion,
        new[]
        {
            new TransparencyEndpoint("Echo.Transparency.v1.GetCapabilities", "function", "none", "JSON object"),
            new TransparencyEndpoint("Echo.Transparency.v1.GetSnapshot", "function", "none", "JSON object"),
            new TransparencyEndpoint("Echo.Transparency.v1.GetEvents", "function", "afterSequence: long, limit: int", "JSON page"),
            new TransparencyEndpoint("Echo.Transparency.v1.Event", "event", "none", "one event JSON string"),
            new TransparencyEndpoint("Echo.Transparency.v1.OpenUi", "action", "none", "none"),
        },
        new TransparencyRetention(
            TransparencyJournal.DefaultMaxEvents,
            TransparencyJournal.DefaultMaxDetailBytes,
            TransparencyJournal.MaxPageSize),
        new[] { "API key", "HMAC secret", "session token", "Authorization header", "X-Echo-Session header", "claim code", "verification code" },
        "read-only observer; OpenUi changes only local UI state");
}

public sealed record TransparencyCaptureSnapshot(
    bool CaptureEnabled,
    bool SocialCaptureEnabled,
    bool NameCacheCaptureEnabled,
    bool SearchCaptureEnabled,
    bool AutoSearchEnabled);

public sealed record TransparencyIdentitySnapshot(
    string Registration,
    string? Tier,
    string? UploaderId,
    CredentialDescriptor ApiKey,
    CredentialDescriptor HmacSecret,
    CredentialDescriptor SessionToken,
    DateTimeOffset? SessionExpiresAt);

public sealed record TransparencyReporterSnapshot(
    ushort TerritoryId,
    float X,
    float Y,
    float Z);

public sealed record TransparencyOutboxSnapshot(
    int Count,
    long Bytes,
    long MaxBytes,
    long EvictedTotal);

public sealed record TransparencyBackoffSnapshot(
    bool ShouldAttempt,
    DateTimeOffset? NextAttemptAt,
    int Failures,
    int BusyResponses);

public sealed record TransparencyUploadSnapshot(
    DateTimeOffset? LastUploadAt,
    bool ServerAllowsIngest,
    bool ServerBusy,
    string? LastError,
    TransparencyBackoffSnapshot Backoff);

public sealed record TransparencySnapshot(
    int SchemaVersion,
    string PluginVersion,
    string Phase,
    TransparencyCaptureSnapshot Capture,
    TransparencyIdentitySnapshot Identity,
    SessionSnapshot Session,
    TransparencyReporterSnapshot? Reporter,
    ushort TerritoryId,
    TransparencyOutboxSnapshot Outbox,
    TransparencyUploadSnapshot Upload,
    TransparencyJournalStats Journal)
{
    public string DiagnosticsMode { get; init; } = "restricted";

    public static TransparencySnapshot Empty(string pluginVersion) => new(
        TransparencyJournal.SchemaVersion,
        pluginVersion,
        "loaded",
        new TransparencyCaptureSnapshot(false, false, false, false, false),
        new TransparencyIdentitySnapshot(
            "unregistered",
            null,
            null,
            new CredentialDescriptor(false, null),
            new CredentialDescriptor(false, null),
            new CredentialDescriptor(false, null),
            null),
        new SessionSnapshot(false, 0, 0, 0, TimeSpan.Zero, null),
        null,
        0,
        new TransparencyOutboxSnapshot(0, 0, 0, 0),
        new TransparencyUploadSnapshot(
            null,
            false,
            false,
            null,
            new TransparencyBackoffSnapshot(true, null, 0, 0)),
        new TransparencyJournalStats(0, 0, 0, 0, 0, 0));

    public static TransparencyReporterSnapshot? FromReporter(ReporterSelf? reporter) =>
        reporter == null
            ? null
            : new TransparencyReporterSnapshot(reporter.TerritoryId, reporter.X, reporter.Y, reporter.Z);
}
