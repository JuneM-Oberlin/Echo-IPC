using System;
using System.IO;

namespace Echo.Core;

public sealed class InstanceLock : IDisposable
{
	private readonly FileStream _handle;

	private InstanceLock(FileStream handle)
	{
		_handle = handle;
	}

	public static InstanceLock? TryAcquire(string path)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
		try
		{
			return new InstanceLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
		}
		catch (IOException)
		{
			return null;
		}
	}

	public void Dispose()
	{
		_handle.Dispose();
	}
}
