using System;
using System.Collections.Generic;

namespace Echo.Core;

public sealed class SessionTracker(Func<DateTimeOffset>? clock = null)
{
	private readonly Func<DateTimeOffset> _clock = clock ?? ((Func<DateTimeOffset>)(() => DateTimeOffset.UtcNow));

	private readonly object _lock = new object();

	private readonly HashSet<ushort> _zones = new HashSet<ushort>();

	private DateTimeOffset? _startedAt;

	private DateTimeOffset? _stoppedAt;

	private int _uploaded;

	private int _newCharacters;

	private long _generation;

	public long Generation
	{
		get
		{
			lock (_lock)
			{
				return _generation;
			}
		}
	}

	private bool Running
	{
		get
		{
			DateTimeOffset? startedAt = _startedAt;
			if (startedAt.HasValue)
			{
				startedAt = _stoppedAt;
				return !startedAt.HasValue;
			}
			return false;
		}
	}

	public void Start()
	{
		lock (_lock)
		{
			_generation++;
			_startedAt = _clock();
			_stoppedAt = null;
			_uploaded = 0;
			_newCharacters = 0;
			_zones.Clear();
		}
	}

	public void Stop()
	{
		lock (_lock)
		{
			DateTimeOffset valueOrDefault = _stoppedAt.GetValueOrDefault();
			if (!_stoppedAt.HasValue)
			{
				valueOrDefault = _clock();
				_stoppedAt = valueOrDefault;
			}
		}
	}

	public void NoteUploaded(int count, long generation)
	{
		lock (_lock)
		{
			if (Running && generation == _generation)
			{
				_uploaded += count;
			}
		}
	}

	public void NoteNewCharacters(int count, long generation)
	{
		lock (_lock)
		{
			if (Running && generation == _generation)
			{
				_newCharacters += count;
			}
		}
	}

	public void NoteTerritory(ushort territoryId)
	{
		lock (_lock)
		{
			if (Running && territoryId != 0)
			{
				_zones.Add(territoryId);
			}
		}
	}

	public SessionSnapshot Snapshot()
	{
		lock (_lock)
		{
			DateTimeOffset? startedAt = _startedAt;
			TimeSpan timeSpan;
			if (startedAt.HasValue)
			{
				DateTimeOffset valueOrDefault = startedAt.GetValueOrDefault();
				timeSpan = (_stoppedAt ?? _clock()) - valueOrDefault;
			}
			else
			{
				timeSpan = TimeSpan.Zero;
			}
			TimeSpan timeSpan2 = timeSpan;
			double? sightingsPerMinute = ((Running && timeSpan2 >= TimeSpan.FromMinutes(1.0)) ? new double?((double)_uploaded / timeSpan2.TotalMinutes) : ((double?)null));
			return new SessionSnapshot(Running, _uploaded, _newCharacters, _zones.Count, timeSpan2, sightingsPerMinute);
		}
	}
}
