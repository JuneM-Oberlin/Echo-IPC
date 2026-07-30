using System;
using System.IO;

namespace Echo.Core;

public static class LegacyIdentityMigrator
{
	public static bool TryAdopt(string configDir, InstancePaths paths)
	{
		if (File.Exists(paths.KeysPath))
		{
			return false;
		}
		string text = Path.Combine(configDir, "keys.bin");
		if (!File.Exists(text))
		{
			return false;
		}
		using InstanceLock instanceLock = InstanceLock.TryAcquire(Path.Combine(configDir, "instance.lock"));
		if (instanceLock == null)
		{
			return false;
		}
		if (!File.Exists(text))
		{
			return false;
		}
		Directory.CreateDirectory(paths.InstanceDir);
		File.Move(text, paths.KeysPath);
		string text2 = Path.Combine(configDir, "outbox.jsonl");
		if (File.Exists(text2) && !File.Exists(paths.OutboxPath))
		{
			try
			{
				File.Move(text2, paths.OutboxPath);
			}
			catch (Exception)
			{
			}
		}
		return true;
	}
}
