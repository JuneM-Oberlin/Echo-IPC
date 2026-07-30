using System.IO;
using System.Text.Json;

namespace Echo.Core;

public sealed class SettingsStore(string path)
{
	private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

	public PersistedSettings Load()
	{
		try
		{
			if (!File.Exists(path))
			{
				return new PersistedSettings();
			}
			return JsonSerializer.Deserialize<PersistedSettings>(File.ReadAllText(path), Json) ?? new PersistedSettings();
		}
		catch
		{
			return new PersistedSettings();
		}
	}

	public void Save(PersistedSettings settings)
	{
		string sourceFileName = path + ".tmp";
		File.WriteAllText(sourceFileName, JsonSerializer.Serialize(settings, Json));
		File.Move(sourceFileName, path, overwrite: true);
	}
}
