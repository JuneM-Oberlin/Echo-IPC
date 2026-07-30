using System;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Echo.Core;

namespace Echo;

internal sealed class SearchSweeper : IDisposable
{
	private static readonly TimeSpan IdleAfter = TimeSpan.FromSeconds(7L);

	private const float MoveEpsilon = 0.5f;

	private readonly IFramework _framework;

	private readonly IObjectTable _objectTable;

	private readonly ICondition _condition;

	private readonly PluginState _state;

	private readonly IPluginLog _log;

	private readonly ITransparencySink _transparency;

	private readonly SearchSweepPlan _plan;

	private Vector3? _lastPos;

	private DateTime _lastMovedAt = DateTime.UtcNow;

	private bool _guardTripped;

	private bool _active;

	private FireResult? _lastFire;

	private bool _errorWarned;

	public SearchSweeper(IFramework framework, IObjectTable objectTable, ICondition condition, PluginState state, IPluginLog log, ITransparencySink? transparency = null)
	{
		_framework = framework;
		_objectTable = objectTable;
		_condition = condition;
		_state = state;
		_log = log;
		_transparency = transparency ?? TransparencySink.None;
		_plan = new SearchSweepPlan(SearchJobBits.SearchableJobIds, new Random());
	}

	public void Enable()
	{
		_framework.Update += OnUpdate;
	}

	public void Dispose()
	{
		_framework.Update -= OnUpdate;
	}

	private void OnUpdate(IFramework _)
	{
		try
		{
			if (_guardTripped)
			{
				return;
			}
			PluginStateSnapshot pluginStateSnapshot = _state.Snapshot();
			if (!pluginStateSnapshot.CaptureEnabled || !pluginStateSnapshot.ServerAllowsIngest || !pluginStateSnapshot.AutoSearchEnabled || !pluginStateSnapshot.SearchCaptureEnabled || pluginStateSnapshot.Standby)
			{
				if (_active)
				{
					Record("auto-search", "stopped", "Automatic player-search sweep stopped because a gate closed.", new
					{
						pluginStateSnapshot.CaptureEnabled,
						pluginStateSnapshot.ServerAllowsIngest,
						pluginStateSnapshot.AutoSearchEnabled,
						pluginStateSnapshot.SearchCaptureEnabled,
						pluginStateSnapshot.Standby
					});
				}
				_active = false;
				return;
			}
			if (!_active)
			{
				_active = true;
				_plan.Reset();
				_lastFire = null;
				_log.Info("Echo auto-search sweep active (fires while idle in a safe zone)");
				Record("auto-search", "started", "Automatic player-search sweep activated.", new { idleAfterSeconds = IdleAfter.TotalSeconds });
			}
			DateTimeOffset utcNow = DateTimeOffset.UtcNow;
			bool gatesOpen = EvaluateGate(utcNow);
			SweepAction sweepAction = _plan.Advance(utcNow, gatesOpen);
			switch (sweepAction.Step)
			{
			case SweepStep.Fire:
			{
				FireResult fireResult = PlayerSearchRequest.Fire(sweepAction.Target, _log);
				Record("auto-search-fire", fireResult.ToString().ToLowerInvariant(), "Automatic player-search request evaluated.", new
				{
					sweepAction.Target.JobId,
					sweepAction.Target.LevelMin,
					sweepAction.Target.LevelMax,
					result = fireResult.ToString()
				});
				if (fireResult != FireResult.Sent)
				{
					_plan.CancelPendingSample();
				}
				if (fireResult == FireResult.StructMismatch)
				{
					_guardTripped = true;
					Record("auto-search-guard", "blocked", "Automatic player-search disabled after a client structure mismatch.", new { result = fireResult.ToString() });
					break;
				}
				if (fireResult != _lastFire)
				{
					IPluginLog log = _log;
					log.Info(fireResult switch
					{
						FireResult.Sent => $"Echo auto-search sending searches (job {sweepAction.Target.JobId} lv {sweepAction.Target.LevelMin}-{sweepAction.Target.LevelMax})", 
						FireResult.NotSent => "Echo auto-search: the client declined the search request; retrying on the normal interval", 
						_ => "Echo auto-search: search proxy unavailable; retrying on the normal interval", 
					});
				}
				else if (fireResult == FireResult.Sent)
				{
					_log.Verbose($"Echo auto-search fired job {sweepAction.Target.JobId} lv {sweepAction.Target.LevelMin}-{sweepAction.Target.LevelMax}");
				}
				_lastFire = fireResult;
				break;
			}
			case SweepStep.Sample:
				var (num, value) = PlayerSearchRequest.ReadResultSummary();
				_log.Verbose($"Echo auto-search job {sweepAction.Target.JobId} returned {num}, sample job={value}");
				_plan.ReportResultCount(num, sweepAction.Target);
				Record("auto-search-sample", "ok", "Automatic player-search result sampled.", new
				{
					sweepAction.Target.JobId,
					sweepAction.Target.LevelMin,
					sweepAction.Target.LevelMax,
					resultCount = num,
					sampleJob = value
				});
				break;
			}
		}
		catch (Exception exception)
		{
			if (!_errorWarned)
			{
				_errorWarned = true;
				_log.Warning(exception, "Echo auto-search sweep failed (repeats log at Verbose)");
			}
			else
			{
				_log.Verbose(exception, "Echo auto-search sweep failed");
			}
			Record("auto-search", "error", "Automatic player-search sweep failed.", new
			{
				exceptionType = exception.GetType().FullName,
				exception.Message
			});
		}
	}

	private void Record(string operation, string outcome, string summary, object details)
	{
		_transparency.Record(new TransparencyEventDraft(
			"collector", operation, "search", outcome, "player-search", summary, TransparencyJson.ToElement(details)));
	}

	private bool EvaluateGate(DateTimeOffset now)
	{
		IPlayerCharacter localPlayer = _objectTable.LocalPlayer;
		if (localPlayer == null)
		{
			_lastPos = null;
			return false;
		}
		Vector3 position = localPlayer.Position;
		Vector3? lastPos = _lastPos;
		if (lastPos.HasValue)
		{
			Vector3 valueOrDefault = lastPos.GetValueOrDefault();
			if (!(Vector3.Distance(position, valueOrDefault) > 0.5f))
			{
				goto IL_0057;
			}
		}
		_lastMovedAt = now.UtcDateTime;
		goto IL_0057;
		IL_0057:
		_lastPos = position;
		if (_condition[ConditionFlag.InCombat] || _condition[ConditionFlag.BoundByDuty] || _condition[ConditionFlag.BoundByDuty56] || _condition[ConditionFlag.BoundByDuty95] || _condition[ConditionFlag.InDeepDungeon] || _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51] || _condition[ConditionFlag.OccupiedInCutSceneEvent] || _condition[ConditionFlag.WatchingCutscene] || _condition[ConditionFlag.LoggingOut])
		{
			return false;
		}
		return now.UtcDateTime - _lastMovedAt >= IdleAfter;
	}
}
