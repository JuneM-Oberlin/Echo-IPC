using System.Threading;
namespace Echo.Core;

public sealed class TransparencySnapshotCache
{
    private TransparencySnapshot _snapshot;

    public TransparencySnapshotCache(string pluginVersion)
    {
        _snapshot = TransparencySnapshot.Empty(pluginVersion);
    }

    public TransparencySnapshot Read() => Volatile.Read(ref _snapshot);

    public void Update(TransparencySnapshot snapshot) => Volatile.Write(ref _snapshot, snapshot);
}
