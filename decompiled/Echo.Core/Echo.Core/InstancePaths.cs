using System.IO;

namespace Echo.Core;

public sealed class InstancePaths(string configDir, ulong contentId)
{
	public string InstanceDir { get; } = Path.Combine(configDir, "instances", contentId.ToString("X16"));

	public string LockPath => Path.Combine(InstanceDir, "instance.lock");

	public string KeysPath => Path.Combine(InstanceDir, "keys.bin");

	public string OutboxPath => Path.Combine(InstanceDir, "outbox.jsonl");
}
