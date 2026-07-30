using System;
using System.Collections.Generic;
using System.Linq;
using Echo.Wire;

namespace Echo.Core;

public sealed class CaptureEngine
{
	private sealed record Seen(DateTimeOffset EmittedAt, DateTimeOffset LastSeenAt, int Hash);

	private readonly Dictionary<ulong, Seen> _seen = new Dictionary<ulong, Seen>();

	private static readonly TimeSpan PruneAfter = TimeSpan.FromHours(1.0);

	private TimeSpan _cadence;

	private TimeSpan _floor = TimeSpan.FromSeconds(10.0);

	private DateTimeOffset? _startedAt;

	private readonly ITransparencySink _transparency;

	public CaptureEngine(TimeSpan? cadence = null, ITransparencySink? transparency = null)
	{
		_cadence = cadence ?? TimeSpan.FromSeconds(30.0);
		_transparency = transparency ?? TransparencySink.None;
	}

	public void SetCadence(TimeSpan value)
	{
		_cadence = value;
	}

	public void SetFloor(TimeSpan value)
	{
		_floor = value;
	}

	public IReadOnlyList<Sighting> Process(IEnumerable<CapturedPlayer> players, ulong localContentId, DateTimeOffset nowUtc, ReporterSelf? reporter = null)
	{
		DateTimeOffset valueOrDefault = _startedAt.GetValueOrDefault();
		if (!_startedAt.HasValue)
		{
			valueOrDefault = nowUtc;
			_startedAt = valueOrDefault;
		}
		bool flag = nowUtc - _startedAt.Value < _floor;
		List<Sighting> list = new List<Sighting>();
		foreach (CapturedPlayer player in players)
		{
			Record("candidate", "observed", player.Source, "Capture candidate observed.", new
			{
				player,
				localContentId,
				reporter
			});
			if (player.ContentId < 18014398509481984L)
			{
				RecordRejection(player, "content_id_below_minimum");
				continue;
			}
			if (player.ContentId == localContentId)
			{
				RecordRejection(player, "local_character");
				continue;
			}
			if (!Protocol.IsValidCharacterName(player.Name))
			{
				RecordRejection(player, "invalid_name");
				continue;
			}
			int num = HashOf(player);
			if (flag)
			{
				if (_seen.TryGetValue(player.ContentId, out Seen value))
				{
					_seen[player.ContentId] = value with
					{
						LastSeenAt = nowUtc
					};
				}
				else
				{
					_seen[player.ContentId] = new Seen(nowUtc, nowUtc, num);
				}
				RecordDeduplication(player, "initial_floor", nowUtc);
			}
			else if (_seen.TryGetValue(player.ContentId, out Seen value2) && nowUtc - value2.EmittedAt < _floor)
			{
				_seen[player.ContentId] = value2 with
				{
					LastSeenAt = nowUtc
				};
				RecordDeduplication(player, "floor", nowUtc);
			}
			else if (_seen.TryGetValue(player.ContentId, out value2) && value2.Hash == num && nowUtc - value2.EmittedAt < _cadence)
			{
				_seen[player.ContentId] = value2 with
				{
					LastSeenAt = nowUtc
				};
				RecordDeduplication(player, "cadence", nowUtc);
			}
			else
			{
				_seen[player.ContentId] = new Seen(nowUtc, nowUtc, num);
				Sighting sighting = new Sighting(player.ContentId, player.Name, player.HomeWorldId, player.CurrentWorldId, player.TerritoryId, player.X, player.Y, player.Z, player.JobId, player.Level, player.FcTag, (player.Customize == null) ? null : Convert.ToBase64String(player.Customize), nowUtc, player.Source, player.AccountId, player.TitleId, player.GrandCompany, player.Equipment, player.MainhandModel, player.OffhandModel, player.HomeWorldName, reporter, player.MountId, player.OnlineStatusId, player.DutyId);
				list.Add(sighting);
				Record("accept", "accepted", player.Source, "Capture candidate accepted.", new
				{
					sighting
				});
			}
		}
		foreach (ulong item in (from kv in _seen
			where nowUtc - kv.Value.LastSeenAt > PruneAfter
			select kv.Key).ToList())
		{
			_seen.Remove(item);
		}
		return list;
	}

	private void RecordRejection(CapturedPlayer player, string reason)
	{
		Record("validate", "rejected", player.Source, $"Capture candidate rejected: {reason}.", new
		{
			reason,
			player
		});
	}

	private void RecordDeduplication(CapturedPlayer player, string reason, DateTimeOffset nowUtc)
	{
		Record("deduplicate", "suppressed", player.Source, $"Capture candidate suppressed: {reason}.", new
		{
			reason,
			player.ContentId,
			nowUtc,
			floorSeconds = _floor.TotalSeconds,
			cadenceSeconds = _cadence.TotalSeconds
		});
	}

	private void Record(string operation, string outcome, string? source, string summary, object details)
	{
		_transparency.Record(new TransparencyEventDraft(
			"capture",
			operation,
			"active",
			outcome,
			source,
			summary,
			TransparencyJson.ToElement(details)));
	}

	private static int HashOf(CapturedPlayer p)
	{
		HashCode hashCode = default(HashCode);
		hashCode.Add(p.Name);
		hashCode.Add(p.HomeWorldId);
		hashCode.Add(p.CurrentWorldId);
		hashCode.Add(p.TerritoryId);
		hashCode.Add(p.JobId);
		hashCode.Add(p.Level);
		hashCode.Add(p.FcTag);
		if (p.Customize != null)
		{
			hashCode.AddBytes(p.Customize);
		}
		hashCode.Add(p.TitleId);
		hashCode.Add(p.GrandCompany);
		hashCode.Add(p.MainhandModel);
		hashCode.Add(p.OffhandModel);
		if (p.Equipment != null)
		{
			foreach (EquipSlot item in p.Equipment)
			{
				hashCode.Add(item);
			}
		}
		hashCode.Add(p.DutyId);
		return hashCode.ToHashCode();
	}
}
