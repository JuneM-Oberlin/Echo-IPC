using System;

namespace Echo.Core;

public sealed class BackoffPolicy
{
	private readonly object _lock = new object();

	private static readonly TimeSpan[] Ladder = new TimeSpan[4]
	{
		TimeSpan.FromMinutes(1.0),
		TimeSpan.FromMinutes(5.0),
		TimeSpan.FromMinutes(15.0),
		TimeSpan.FromMinutes(60.0)
	};

	public static readonly TimeSpan BusyDelay = TimeSpan.FromMinutes(2.0);

	private int _failures;

	private int _busyResponses;

	public DateTimeOffset? NextAttemptAt { get; private set; }

	public void RecordFailure(DateTimeOffset nowUtc)
	{
		lock (_lock)
		{
			TimeSpan timeSpan = Ladder[Math.Min(_failures, Ladder.Length - 1)];
			_failures++;
			NextAttemptAt = nowUtc + timeSpan;
		}
	}

	public void RecordBusy(DateTimeOffset nowUtc)
	{
		lock (_lock)
		{
			_busyResponses++;
			NextAttemptAt = nowUtc + BusyDelay;
		}
	}

	public void RecordSuccess()
	{
		lock (_lock)
		{
			_failures = 0;
			NextAttemptAt = null;
		}
	}

	public bool ShouldAttempt(DateTimeOffset nowUtc)
	{
		lock (_lock)
		{
			if (NextAttemptAt.HasValue)
			{
				DateTimeOffset? nextAttemptAt = NextAttemptAt;
				return nowUtc >= nextAttemptAt;
			}
			return true;
		}
	}

	public TransparencyBackoffSnapshot Snapshot(DateTimeOffset nowUtc)
	{
		lock (_lock)
		{
			return new TransparencyBackoffSnapshot(
				!NextAttemptAt.HasValue || nowUtc >= NextAttemptAt.Value,
				NextAttemptAt,
				_failures,
				_busyResponses);
		}
	}
}
