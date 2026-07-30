using System;
using System.Collections.Generic;
using System.Linq;

namespace Echo.Core;

public sealed class TransparencyViewState
{
    private long? _pausedAtSequence;

    public string Search { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public bool Paused => _pausedAtSequence.HasValue;

    public void SetPaused(bool paused, TransparencyJournalStats journal)
    {
        _pausedAtSequence = paused ? journal.LastAssignedSequence : null;
    }

    public IReadOnlyList<TransparencyEvent> Filter(IEnumerable<TransparencyEvent> events)
    {
        return events.Where(value =>
                (!_pausedAtSequence.HasValue || value.Sequence <= _pausedAtSequence.Value)
                && Match(value.Category, Category)
                && Match(value.Source, Source)
                && Match(value.Outcome, Outcome)
                && (string.IsNullOrWhiteSpace(Search)
                    || value.Summary.Contains(Search, StringComparison.OrdinalIgnoreCase)
                    || value.Operation.Contains(Search, StringComparison.OrdinalIgnoreCase)
                    || value.Details.GetRawText().Contains(Search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(value => value.Sequence)
            .ToArray();
    }

    private static bool Match(string? value, string filter) =>
        string.IsNullOrWhiteSpace(filter)
        || string.Equals(value, filter, StringComparison.OrdinalIgnoreCase);
}
