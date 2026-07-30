using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Echo.Core;

public sealed class TransparencyJournal : ITransparencySink
{
    public const int SchemaVersion = 1;
    public const int DefaultMaxEvents = 5_000;
    public const long DefaultMaxDetailBytes = 64L * 1024 * 1024;
    public const int MaxPageSize = 500;

    private readonly object _lock = new();
    private readonly List<TransparencyEvent> _events = new();
    private readonly int _maxEvents;
    private readonly long _maxDetailBytes;
    private readonly Func<DateTimeOffset> _clock;
    private long _nextSequence;
    private long _retainedBytes;
    private long _evictedEvents;

    public TransparencyJournal(
        int maxEvents = DefaultMaxEvents,
        long maxDetailBytes = DefaultMaxDetailBytes,
        Func<DateTimeOffset>? clock = null)
    {
        if (maxEvents < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEvents));
        }
        if (maxDetailBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDetailBytes));
        }

        _maxEvents = maxEvents;
        _maxDetailBytes = maxDetailBytes;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public event Action<TransparencyEvent>? Recorded;

    public void Record(TransparencyEventDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        TransparencyEvent recorded;
        lock (_lock)
        {
            var details = draft.Details.Clone();
            var detailBytes = Encoding.UTF8.GetByteCount(details.GetRawText());
            recorded = new TransparencyEvent(
                SchemaVersion,
                ++_nextSequence,
                _clock(),
                draft.Category,
                draft.Operation,
                draft.Phase,
                draft.Outcome,
                draft.Source,
                draft.Summary,
                details,
                detailBytes);
            _events.Add(recorded);
            _retainedBytes += detailBytes;

            while (_events.Count > _maxEvents || _retainedBytes > _maxDetailBytes)
            {
                var evicted = _events[0];
                _events.RemoveAt(0);
                _retainedBytes -= evicted.DetailBytes;
                _evictedEvents++;
            }
        }

        Recorded?.Invoke(recorded);
    }

    public TransparencyPage GetEvents(long afterSequence, int limit)
    {
        var clampedLimit = Math.Clamp(limit, 1, MaxPageSize);
        lock (_lock)
        {
            var firstRetained = _events.Count == 0 ? 0 : _events[0].Sequence;
            if (afterSequence < 0)
            {
                return new TransparencyPage(
                    SchemaVersion,
                    afterSequence,
                    clampedLimit,
                    firstRetained,
                    _nextSequence,
                    Array.Empty<TransparencyEvent>(),
                    false,
                    new TransparencyRequestError(
                        "invalid_after_sequence",
                        "afterSequence must be zero or greater."));
            }

            var available = _events.Where(value => value.Sequence > afterSequence).ToArray();
            return new TransparencyPage(
                SchemaVersion,
                afterSequence,
                clampedLimit,
                firstRetained,
                _nextSequence,
                available.Take(clampedLimit).ToArray(),
                available.Length > clampedLimit,
                null);
        }
    }

    public TransparencyJournalStats SnapshotStats()
    {
        lock (_lock)
        {
            return new TransparencyJournalStats(
                _events.Count == 0 ? 0 : _events[0].Sequence,
                _events.Count == 0 ? 0 : _events[^1].Sequence,
                _events.Count,
                _retainedBytes,
                _evictedEvents,
                _nextSequence);
        }
    }

    public int Clear()
    {
        lock (_lock)
        {
            var removed = _events.Count;
            _events.Clear();
            _retainedBytes = 0;
            return removed;
        }
    }
}
