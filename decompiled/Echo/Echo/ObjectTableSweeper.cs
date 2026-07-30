using System;
using System.Collections.Generic;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using Echo.Core;
using Echo.Wire;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace Echo;

internal sealed class ObjectTableSweeper(IFramework framework, IObjectTable objectTable, IClientState clientState, CaptureEngine captureEngine, Outbox outbox, PluginState state, IPluginLog log, ITransparencySink? transparency = null) : IDisposable
{
	private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(5L);

	private static readonly TimeSpan SpawnDiffInterval = TimeSpan.FromSeconds(1L);

	private DateTime _lastSweep = DateTime.MinValue;

	private DateTime _lastDiff = DateTime.MinValue;

	private readonly HashSet<ulong> _present = new HashSet<ulong>();

	public void Enable()
	{
		framework.Update += OnUpdate;
	}

	public void Dispose()
	{
		framework.Update -= OnUpdate;
	}

	private unsafe void OnUpdate(IFramework _)
	{
		try
		{
			DateTime utcNow = DateTime.UtcNow;
			bool flag = utcNow - _lastSweep >= SweepInterval;
			bool flag2 = utcNow - _lastDiff >= SpawnDiffInterval;
			if (!flag && !flag2)
			{
				return;
			}
			PluginStateSnapshot pluginStateSnapshot = state.Snapshot();
			if (!pluginStateSnapshot.CaptureEnabled || !pluginStateSnapshot.ServerAllowsIngest)
			{
				return;
			}
			IPlayerCharacter localPlayer = objectTable.LocalPlayer;
			if (localPlayer == null)
			{
				return;
			}
			ushort num = (ushort)clientState.TerritoryType;
			ReporterSelf reporter = new ReporterSelf(num, localPlayer.Position.X, localPlayer.Position.Y, localPlayer.Position.Z);
			state.SetReporter(reporter);
			BattleChara* address = (BattleChara*)localPlayer.Address;
			ulong contentId = address->ContentId;
			HashSet<ulong> hashSet = new HashSet<ulong>();
			List<CapturedPlayer> list = (flag ? new List<CapturedPlayer>() : null);
			List<CapturedPlayer> list2 = (flag2 ? new List<CapturedPlayer>() : null);
			foreach (IBattleChara playerObject in objectTable.PlayerObjects)
			{
				if (!(playerObject is IPlayerCharacter playerCharacter))
				{
					continue;
				}
				BattleChara* address2 = (BattleChara*)playerCharacter.Address;
				ulong contentId2 = address2->ContentId;
				hashSet.Add(contentId2);
				if (contentId2 != contentId)
				{
					if (flag2 && !_present.Contains(contentId2))
					{
						list2.Add(Capture(playerCharacter, address2, num, "spawn"));
					}
					if (flag)
					{
						list.Add(Capture(playerCharacter, address2, num, "sweep"));
					}
				}
			}
			if (flag2)
			{
				_lastDiff = utcNow;
				_present.Clear();
				_present.UnionWith(hashSet);
				Emit(captureEngine, list2, contentId, reporter, "object-table-spawn");
			}
			if (flag)
			{
				_lastSweep = utcNow;
				Emit(captureEngine, list, contentId, reporter, "object-table-sweep");
				state.SetOutboxDepth(outbox.Count());
			}
		}
		catch (Exception exception)
		{
			log.Verbose(exception, "Echo sweep failed");
			Record("object-table-sweep", "error", "Object-table collection failed.", new
			{
				exceptionType = exception.GetType().FullName,
				exception.Message
			});
		}
	}

	private void Emit(CaptureEngine engine, List<CapturedPlayer> captured, ulong localContentId, ReporterSelf reporter, string operation)
	{
		IReadOnlyList<Sighting> accepted = engine.Process(captured, localContentId, DateTimeOffset.UtcNow, reporter);
		foreach (Sighting item in accepted)
		{
			outbox.Append(JsonSerializer.Serialize(item, WireJson.Options));
		}
		Record(operation, "ok", "Object-table collector sweep completed.", new
		{
			observed = captured.Count,
			accepted = accepted.Count,
			reporter
		});
	}

	private void Record(string operation, string outcome, string summary, object details)
	{
		(transparency ?? TransparencySink.None).Record(new TransparencyEventDraft(
			"collector", operation, "capture", outcome, "object-table", summary, TransparencyJson.ToElement(details)));
	}

	private unsafe static CapturedPlayer Capture(IPlayerCharacter pc, BattleChara* chara, ushort territory, string source)
	{
		List<EquipSlot> list = new List<EquipSlot>(10);
		Span<EquipmentModelId> equipmentModelIds = chara->DrawData.EquipmentModelIds;
		for (int i = 0; i < equipmentModelIds.Length; i++)
		{
			ref EquipmentModelId reference = ref equipmentModelIds[i];
			list.Add(new EquipSlot(reference.Id, reference.Variant, reference.Stain0, reference.Stain1));
		}
		ulong contentId = chara->ContentId;
		string textValue = pc.Name.TextValue;
		uint rowId = pc.HomeWorld.RowId;
		uint rowId2 = pc.CurrentWorld.RowId;
		float x = pc.Position.X;
		float y = pc.Position.Y;
		float z = pc.Position.Z;
		byte jobId = (byte)pc.ClassJob.RowId;
		byte level = pc.Level;
		string textValue2 = pc.CompanyTag.TextValue;
		return new CapturedPlayer(contentId, textValue, rowId, rowId2, territory, x, y, z, jobId, level, (textValue2 != null && textValue2.Length > 0) ? textValue2 : null, (pc.Customize.Length > 0) ? pc.Customize.ToArray() : null, source, chara->AccountId, chara->TitleId, chara->Battalion, list, chara->DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value, chara->DrawData.Weapon(DrawDataContainer.WeaponSlot.OffHand).ModelId.Value, pc.HomeWorld.ValueNullable?.Name.ExtractText() ?? string.Empty, (ushort)(pc.CurrentMount?.RowId ?? 0), (ushort)pc.OnlineStatus.RowId, 0);
	}
}
