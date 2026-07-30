using System;
using System.Threading;
using System.Threading.Tasks;

namespace Echo.Core;

public sealed class CachedFetch<T>(TimeSpan maxAge, Func<DateTimeOffset>? clock = null) where T : class
{
	private readonly Func<DateTimeOffset> _clock = clock ?? ((Func<DateTimeOffset>)(() => DateTimeOffset.UtcNow));

	private long _fetchedAtTicks;

	private volatile bool _busy;

	private T? _value;

	public bool Busy => _busy;

	public T? Get(Func<Task<T?>> fetch)
	{
		DateTimeOffset dateTimeOffset = new DateTimeOffset(Interlocked.Read(in _fetchedAtTicks), TimeSpan.Zero);
		if (!_busy && _clock() - dateTimeOffset > maxAge)
		{
			_ = RefreshAsync(fetch);
		}
		return _value;
	}

	public void Invalidate()
	{
		Interlocked.Exchange(ref _fetchedAtTicks, 0L);
	}

	private async Task RefreshAsync(Func<Task<T?>> fetch)
	{
		_busy = true;
		try
		{
			Interlocked.Exchange(ref _fetchedAtTicks, _clock().UtcTicks);
			await Task.Yield();
			T val = await fetch();
			if (val != null)
			{
				_value = val;
			}
		}
		catch
		{
		}
		finally
		{
			_busy = false;
		}
	}
}
