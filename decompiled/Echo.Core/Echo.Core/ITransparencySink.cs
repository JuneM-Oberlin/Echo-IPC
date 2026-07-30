using System.Text.Json;

namespace Echo.Core;

public sealed record TransparencyEventDraft(
    string Category,
    string Operation,
    string Phase,
    string Outcome,
    string? Source,
    string Summary,
    JsonElement Details);

public interface ITransparencySink
{
    void Record(TransparencyEventDraft draft);
}

public static class TransparencySink
{
    public static ITransparencySink None { get; } = new NoOpTransparencySink();

    private sealed class NoOpTransparencySink : ITransparencySink
    {
        public void Record(TransparencyEventDraft draft)
        {
        }
    }
}
