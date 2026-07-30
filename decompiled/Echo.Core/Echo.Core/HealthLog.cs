using System;
using System.Collections.Generic;
using System.Linq;

namespace Echo.Core;

public sealed class HealthLog(int capacity = 5, Func<DateTimeOffset>? clock = null)
{
	private readonly Func<DateTimeOffset> _clock = clock ?? ((Func<DateTimeOffset>)(() => DateTimeOffset.UtcNow));

	private readonly object _lock = new object();

	private readonly List<HealthEntry> _entries = new List<HealthEntry>();

	private long _epoch;

	public long Epoch
	{
		get
		{
			lock (_lock)
			{
				return _epoch;
			}
		}
	}

	public void Reset()
	{
		lock (_lock)
		{
			_entries.Clear();
			_epoch++;
		}
	}

	public void Record(string description, long epoch)
	{
		lock (_lock)
		{
			if (epoch != _epoch)
			{
				return;
			}
			if (_entries.Count > 0)
			{
				HealthEntry healthEntry = _entries[0];
				if ((object)healthEntry != null && !healthEntry.Recovered && healthEntry.Description == description)
				{
					return;
				}
			}
			_entries.Insert(0, new HealthEntry(_clock(), description, Recovered: false));
			if (_entries.Count > capacity)
			{
				_entries.RemoveAt(_entries.Count - 1);
			}
		}
	}

	public void MarkRecovered(long epoch)
	{
		lock (_lock)
		{
			if (epoch != _epoch)
			{
				return;
			}
			for (int i = 0; i < _entries.Count; i++)
			{
				if (!_entries[i].Recovered)
				{
					_entries[i] = _entries[i]with
					{
						Recovered = true
					};
				}
			}
		}
	}

	public IReadOnlyList<HealthEntry> Entries()
	{
		lock (_lock)
		{
			return _entries.ToList();
		}
	}
}
