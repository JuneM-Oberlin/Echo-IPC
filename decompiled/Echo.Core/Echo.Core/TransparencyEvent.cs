using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Echo.Core;

public sealed record TransparencyEvent(
    int SchemaVersion,
    long Sequence,
    DateTimeOffset TimestampUtc,
    string Category,
    string Operation,
    string Phase,
    string Outcome,
    string? Source,
    string Summary,
    JsonElement Details,
    long DetailBytes);

public sealed record TransparencyRequestError(string Code, string Message);

public sealed record TransparencyPage(
    int SchemaVersion,
    long AfterSequence,
    int Limit,
    long FirstRetainedSequence,
    long LastSequence,
    IReadOnlyList<TransparencyEvent> Events,
    bool HasMore,
    TransparencyRequestError? Error);

public sealed record TransparencyJournalStats(
    long FirstSequence,
    long LastSequence,
    int RetainedCount,
    long RetainedBytes,
    long EvictedEvents,
    long LastAssignedSequence);
