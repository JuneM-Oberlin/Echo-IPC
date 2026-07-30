using System;
using System.Text;

namespace Echo.Core;

public static class TransparencyExport
{
    public static string ToJsonLines(
        TransparencyJournal journal,
        TransparencyProjector projector,
        TransparencyDiagnosticsMode mode)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ArgumentNullException.ThrowIfNull(projector);

        var output = new StringBuilder();
        long lastSequence = journal.SnapshotStats().LastAssignedSequence;
        long cursor = 0;
        while (cursor < lastSequence)
        {
            var page = journal.GetEvents(cursor, TransparencyJournal.MaxPageSize);
            foreach (var item in page.Events)
            {
                if (item.Sequence > lastSequence)
                {
                    return output.ToString();
                }

                output.AppendLine(TransparencyJson.Serialize(projector.ProjectEvent(item, mode)));
                cursor = item.Sequence;
            }

            if (cursor >= lastSequence || !page.HasMore || page.Events.Count == 0)
            {
                return output.ToString();
            }
        }

        return output.ToString();
    }
}
