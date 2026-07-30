using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Echo.Core;

public sealed class Outbox
{
	private readonly object _lock = new object();

	private readonly string _path;

	private readonly long _maxBytes;

	private long _evicted;

	private readonly ITransparencySink _transparency;

	public long MaxBytes => _maxBytes;

	public long EvictedTotal
	{
		get
		{
			lock (_lock)
			{
				return _evicted;
			}
		}
	}

	public Outbox(string path, long maxBytes = 52428800L, ITransparencySink? transparency = null)
	{
		_path = path;
		_maxBytes = maxBytes;
		_transparency = transparency ?? TransparencySink.None;
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
		TruncateTornTail();
	}

	public void Append(string jsonLine)
	{
		TransparencyEventDraft draft;
		lock (_lock)
		{
			byte[] bytes = Encoding.UTF8.GetBytes(jsonLine + "\n");
			int beforeCount = ReadLines().Count();
			long beforeBytes = File.Exists(_path) ? new FileInfo(_path).Length : 0;
			if (bytes.Length > _maxBytes)
			{
				_evicted++;
				draft = Draft("append", "rejected", "Outbox line rejected because it exceeds the durable limit.", new
				{
					reason = "line_exceeds_max_bytes",
					lineBytes = bytes.Length,
					beforeCount,
					afterCount = beforeCount,
					beforeBytes,
					afterBytes = beforeBytes,
					evictedThisOperation = 1L,
					evictedTotal = _evicted
				});
			}
			else
			{
				int evictedThisOperation = 0;
				if (beforeBytes + bytes.Length > _maxBytes)
				{
					evictedThisOperation = EvictOldest(beforeBytes + bytes.Length - _maxBytes);
				}
				using FileStream fileStream = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
				fileStream.Write(bytes);
				fileStream.Flush(flushToDisk: true);
				long afterBytes = new FileInfo(_path).Length;
				int afterCount = ReadLines().Count();
				draft = Draft("append", "accepted", "Outbox line appended.", new
				{
					lineBytes = bytes.Length,
					beforeCount,
					afterCount,
					beforeBytes,
					afterBytes,
					evictedThisOperation,
					evictedTotal = _evicted
				});
			}
		}
		_transparency.Record(draft);
	}

	public IReadOnlyList<string> Peek(int max)
	{
		IReadOnlyList<string> result;
		TransparencyEventDraft draft;
		lock (_lock)
		{
			result = ReadLines().Take(max).ToList();
			draft = Draft("peek", "ok", "Outbox lines selected for batching.", new
			{
				requested = max,
				returned = result.Count,
				depth = ReadLines().Count(),
				bytes = File.Exists(_path) ? new FileInfo(_path).Length : 0
			});
		}
		_transparency.Record(draft);
		return result;
	}

	public int Commit(int count)
	{
		int result;
		TransparencyEventDraft draft;
		lock (_lock)
		{
			int before = ReadLines().Count();
			long beforeBytes = File.Exists(_path) ? new FileInfo(_path).Length : 0;
			result = RewriteWithout(count);
			draft = Draft("commit", "ok", "Outbox lines committed after upload.", new
			{
				requested = count,
				removed = before - result,
				remaining = result,
				beforeBytes,
				afterBytes = File.Exists(_path) ? new FileInfo(_path).Length : 0
			});
		}
		_transparency.Record(draft);
		return result;
	}

	public int Count()
	{
		lock (_lock)
		{
			return ReadLines().Count();
		}
	}

	public long SizeBytes()
	{
		lock (_lock)
		{
			return File.Exists(_path) ? new FileInfo(_path).Length : 0;
		}
	}

	private IEnumerable<string> ReadLines()
	{
		if (!File.Exists(_path))
		{
			yield break;
		}
		using StreamReader reader = new StreamReader(new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
		while (true)
		{
			string text = reader.ReadLine();
			if (text != null)
			{
				if (text.Length > 0)
				{
					yield return text;
				}
				continue;
			}
			break;
		}
	}

	private void TruncateTornTail()
	{
		if (!File.Exists(_path))
		{
			return;
		}
		using FileStream fileStream = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
		if (fileStream.Length != 0L)
		{
			fileStream.Seek(-1L, SeekOrigin.End);
			if (fileStream.ReadByte() != 10)
			{
				byte[] array = new byte[fileStream.Length];
				fileStream.Position = 0L;
				fileStream.ReadExactly(array);
				int num = Array.LastIndexOf(array, (byte)10);
				fileStream.SetLength(num + 1);
			}
		}
	}

	private int EvictOldest(long bytesToFree)
	{
		List<string> list = ReadLines().ToList();
		long num = 0L;
		int num2 = 0;
		foreach (string item in list)
		{
			if (num >= bytesToFree)
			{
				break;
			}
			num += Encoding.UTF8.GetByteCount(item) + 1;
			num2++;
		}
		_evicted += num2;
		WriteAll(list.Skip(num2));
		return num2;
	}

	private int RewriteWithout(int count)
	{
		List<string> list = ReadLines().Skip(count).ToList();
		WriteAll(list);
		return list.Count;
	}

	private void WriteAll(IEnumerable<string> lines)
	{
		string text = _path + ".tmp";
		using (FileStream fileStream = new FileStream(text, FileMode.Create, FileAccess.Write, FileShare.None))
		{
			foreach (string line in lines)
			{
				fileStream.Write(Encoding.UTF8.GetBytes(line + "\n"));
			}
			fileStream.Flush(flushToDisk: true);
		}
		File.Move(text, _path, overwrite: true);
	}

	private static TransparencyEventDraft Draft(string operation, string outcome, string summary, object details)
	{
		return new TransparencyEventDraft(
			"outbox",
			operation,
			"active",
			outcome,
			null,
			summary,
			TransparencyJson.ToElement(details));
	}
}
