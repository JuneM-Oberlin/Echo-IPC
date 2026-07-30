using System;
using System.Collections.Generic;

namespace Echo.Core;

public sealed class SearchSweepPlan
{
	private readonly IReadOnlyList<byte> _jobs;

	private readonly Random _rng;

	private readonly SweepTiming _t;

	private readonly List<byte> _rotation = new List<byte>();

	private int _rotationIndex;

	private readonly Queue<SweepTarget> _drillQueue = new Queue<SweepTarget>();

	private DateTimeOffset _nextFireAt = DateTimeOffset.MinValue;

	private bool _awaitingSample;

	private SweepTarget _pendingSample;

	private DateTimeOffset _sampleAt;

	private int _sinceLastPause;

	private int _pauseAfter;

	public SearchSweepPlan(IReadOnlyList<byte> jobs, Random rng, SweepTiming? timing = null)
	{
		if (jobs == null || jobs.Count == 0)
		{
			throw new ArgumentException("at least one job is required", "jobs");
		}
		_jobs = jobs;
		_rng = rng;
		_t = timing ?? SweepTiming.Default;
		_pauseAfter = NextPauseThreshold();
	}

	public SweepAction Advance(DateTimeOffset now, bool gatesOpen)
	{
		if (_awaitingSample && now >= _sampleAt)
		{
			_awaitingSample = false;
			return new SweepAction(SweepStep.Sample, _pendingSample);
		}
		if (_awaitingSample || !gatesOpen || now < _nextFireAt)
		{
			return new SweepAction(SweepStep.None, default(SweepTarget));
		}
		SweepTarget target = (_pendingSample = NextTarget());
		_awaitingSample = true;
		_sampleAt = now + _t.SettleDelay;
		_nextFireAt = now + NextInterval();
		return new SweepAction(SweepStep.Fire, target);
	}

	public void ReportResultCount(int count, SweepTarget sampled)
	{
		if (count < _t.DrillThreshold || sampled.LevelMin != 1 || sampled.LevelMax != 100)
		{
			return;
		}
		foreach (var (levelMin, levelMax) in SweepTiming.LevelBands)
		{
			_drillQueue.Enqueue(new SweepTarget(sampled.JobId, levelMin, levelMax));
		}
	}

	public void Reset()
	{
		_awaitingSample = false;
		_nextFireAt = DateTimeOffset.MinValue;
	}

	public void CancelPendingSample()
	{
		_awaitingSample = false;
	}

	private SweepTarget NextTarget()
	{
		if (_drillQueue.Count > 0)
		{
			return _drillQueue.Dequeue();
		}
		if (_rotationIndex >= _rotation.Count)
		{
			Reshuffle();
		}
		return new SweepTarget(_rotation[_rotationIndex++], 1, 100);
	}

	private void Reshuffle()
	{
		_rotation.Clear();
		_rotation.AddRange(_jobs);
		for (int num = _rotation.Count - 1; num > 0; num--)
		{
			int num2 = _rng.Next(num + 1);
			List<byte> rotation = _rotation;
			int index = num;
			List<byte> rotation2 = _rotation;
			int index2 = num2;
			byte value = _rotation[num2];
			byte value2 = _rotation[num];
			rotation[index] = value;
			rotation2[index2] = value2;
		}
		_rotationIndex = 0;
	}

	private TimeSpan NextInterval()
	{
		if (++_sinceLastPause >= _pauseAfter)
		{
			_sinceLastPause = 0;
			_pauseAfter = NextPauseThreshold();
			return RandomBetween(_t.PauseMin, _t.PauseMax);
		}
		return RandomBetween(_t.MinInterval, _t.MaxInterval);
	}

	private int NextPauseThreshold()
	{
		int num = Math.Max(1, _t.PauseEvery / 4);
		return _t.PauseEvery + _rng.Next(-num, num + 1);
	}

	private TimeSpan RandomBetween(TimeSpan lo, TimeSpan hi)
	{
		return TimeSpan.FromTicks((long)((double)lo.Ticks + _rng.NextDouble() * (double)(hi.Ticks - lo.Ticks)));
	}
}
