using System;
using System.Collections.Generic;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Party;
using Dalamud.Plugin.Services;
using Echo.Core;
using Echo.Wire;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.UI.Info;
using Lumina.Excel.Sheets;

namespace Echo;

internal sealed class SocialCollector(IFramework framework, IPartyList partyList, IObjectTable objectTable, IDataManager dataManager, CaptureEngine socialEngine, CaptureEngine searchEngine, Outbox outbox, PluginState state, IPluginLog log, ITransparencySink? transparency = null) : IDisposable
{
	private static readonly TimeSpan PartyInterval = TimeSpan.FromSeconds(15L);

	private static readonly TimeSpan RosterInterval = TimeSpan.FromSeconds(60L);

	private static readonly TimeSpan SearchInterval = TimeSpan.FromSeconds(15L);

	private DateTime _lastParty = DateTime.MinValue;

	private DateTime _lastRoster = DateTime.MinValue;

	private DateTime _lastSearch = DateTime.MinValue;

	public void Enable()
	{
		framework.Update += OnUpdate;
	}

	public void Dispose()
	{
		framework.Update -= OnUpdate;
	}

	private string? WorldName(uint worldId)
	{
		if (worldId != 0)
		{
			return dataManager.GetExcelSheet<World>().GetRowOrDefault(worldId)?.Name.ExtractText();
		}
		return null;
	}

	private unsafe void OnUpdate(IFramework _)
	{
		try
		{
			PluginStateSnapshot pluginStateSnapshot = state.Snapshot();
			if (!pluginStateSnapshot.CaptureEnabled || !pluginStateSnapshot.ServerAllowsIngest || (!pluginStateSnapshot.SocialCaptureEnabled && !pluginStateSnapshot.SearchCaptureEnabled))
			{
				return;
			}
			IPlayerCharacter localPlayer = objectTable.LocalPlayer;
			if (localPlayer == null)
			{
				return;
			}
			ulong localContentId = ReadLocalContentId(localPlayer);
			DateTime utcNow = DateTime.UtcNow;
			List<CapturedPlayer> list = new List<CapturedPlayer>();
			List<CapturedPlayer> list2 = new List<CapturedPlayer>();
			bool socialDue = false;
			bool searchDue = false;
			if (pluginStateSnapshot.SocialCaptureEnabled && utcNow - _lastParty >= PartyInterval)
			{
				socialDue = true;
				_lastParty = utcNow;
				InfoProxyCrossRealm* ptr = InfoProxyCrossRealm.Instance();
				if (ptr != null && ptr->IsCrossRealm && ptr->GroupCount > 0)
				{
					Span<CrossRealmGroup> crossRealmGroups = ptr->CrossRealmGroups;
					Span<CrossRealmGroup> span = crossRealmGroups[..Math.Min(ptr->GroupCount, crossRealmGroups.Length)];
					for (int i = 0; i < span.Length; i++)
					{
						ref CrossRealmGroup reference = ref span[i];
						CrossRealmGroup crossRealmGroup = reference;
						Span<CrossRealmMember> groupMembers = crossRealmGroup.GroupMembers;
						Span<CrossRealmMember> span2 = groupMembers[..Math.Min(reference.GroupMemberCount, groupMembers.Length)];
						for (int j = 0; j < span2.Length; j++)
						{
							ref CrossRealmMember reference2 = ref span2[j];
							ulong contentId = reference2.ContentId;
							CrossRealmMember crossRealmMember = reference2;
							CapturedPlayer capturedPlayer = CrossRealmCapture.TryMap(contentId, crossRealmMember.NameString, reference2.HomeWorld, reference2.CurrentWorld, reference2.ClassJobId, reference2.Level, (reference2.HomeWorld > 0) ? WorldName((uint)reference2.HomeWorld) : null);
							if ((object)capturedPlayer != null)
							{
								list.Add(capturedPlayer);
							}
						}
					}
				}
				else
				{
					foreach (IPartyMember item in partyList)
					{
						ulong contentId2 = item.ContentId;
						uint rowId = item.World.RowId;
						if (contentId2 != 0L && rowId != 0)
						{
							list.Add(new CapturedPlayer(contentId2, item.Name.TextValue, rowId, rowId, 0, 0f, 0f, 0f, (byte)item.ClassJob.RowId, item.Level, null, null, "social", 0uL, 0, 0, null, 0uL, 0uL, WorldName(rowId), 0, 0, 0));
						}
					}
				}
			}
			if (pluginStateSnapshot.SocialCaptureEnabled && utcNow - _lastRoster >= RosterInterval)
			{
				socialDue = true;
				_lastRoster = utcNow;
				CollectProxy(InfoProxyId.FreeCompanyMember, list);
				CollectProxy(InfoProxyId.FriendList, list);
				CollectProxy(InfoProxyId.LinkshellMember, list);
				CollectProxy(InfoProxyId.CrossWorldLinkshellMember, list);
				CollectProxy(InfoProxyId.NoviceNetworkMember, list);
				CollectProxy(InfoProxyId.NoviceNetworkMentor, list);
			}
			if (pluginStateSnapshot.SearchCaptureEnabled && utcNow - _lastSearch >= SearchInterval)
			{
				searchDue = true;
				_lastSearch = utcNow;
				CollectSearchProxy(list2);
			}
			if (!socialDue && !searchDue)
			{
				return;
			}
			ReporterSelf reporter = state.Snapshot().Reporter;
			DateTimeOffset utcNow2 = DateTimeOffset.UtcNow;
			IReadOnlyList<Sighting> socialAccepted = socialEngine.Process(list, localContentId, utcNow2, reporter);
			foreach (Sighting item2 in socialAccepted)
			{
				outbox.Append(JsonSerializer.Serialize(item2, WireJson.Options));
			}
			IReadOnlyList<Sighting> searchAccepted = searchEngine.Process(list2, localContentId, utcNow2, reporter);
			foreach (Sighting item3 in searchAccepted)
			{
				outbox.Append(JsonSerializer.Serialize(item3, WireJson.Options));
			}
			if (socialDue)
			{
				Record("social-list-sweep", "social-list", "ok", "Social-list collector sweep completed.", new
				{
					observed = list.Count,
					accepted = socialAccepted.Count,
					reporter
				});
			}
			if (searchDue)
			{
				Record("player-search-sweep", "player-search", "ok", "Player-search collector sweep completed.", new
				{
					observed = list2.Count,
					accepted = searchAccepted.Count,
					reporter
				});
			}
			if (list2.Count > 0)
			{
				log.Verbose($"Echo search capture: read {list2.Count}, uploaded {searchAccepted.Count} new");
			}
		}
		catch (Exception exception)
		{
			log.Verbose(exception, "Echo social collection failed");
			Record("social-collector", "social-list", "error", "Social or player-search collection failed.", new
			{
				exceptionType = exception.GetType().FullName,
				exception.Message
			});
		}
	}

	private void Record(string operation, string source, string outcome, string summary, object details)
	{
		(transparency ?? TransparencySink.None).Record(new TransparencyEventDraft(
			"collector", operation, "capture", outcome, source, summary, TransparencyJson.ToElement(details)));
	}

	private unsafe void CollectProxy(InfoProxyId id, List<CapturedPlayer> captured)
	{
		InfoModule* ptr = InfoModule.Instance();
		if (ptr == null)
		{
			return;
		}
		InfoProxyCommonList* infoProxyById = (InfoProxyCommonList*)ptr->GetInfoProxyById(id);
		if (infoProxyById == null)
		{
			return;
		}
		ReadOnlySpan<InfoProxyCommonList.CharacterData> charDataSpan = infoProxyById->CharDataSpan;
		for (int i = 0; i < charDataSpan.Length; i++)
		{
			ref readonly InfoProxyCommonList.CharacterData reference = ref charDataSpan[i];
			ulong contentId = reference.ContentId;
			uint homeWorld = reference.HomeWorld;
			if (contentId != 0L && homeWorld != 0)
			{
				captured.Add(new CapturedPlayer(contentId, reference.NameString, homeWorld, homeWorld, 0, 0f, 0f, 0f, reference.Job, 0, string.IsNullOrEmpty(reference.FCTagString) ? null : reference.FCTagString, null, "social", reference.AccountId, 0, 0, null, 0uL, 0uL, WorldName(homeWorld), 0, 0, 0));
			}
		}
	}

	private unsafe void CollectSearchProxy(List<CapturedPlayer> searched)
	{
		InfoModule* ptr = InfoModule.Instance();
		if (ptr == null)
		{
			return;
		}
		InfoProxyCommonList* infoProxyById = (InfoProxyCommonList*)ptr->GetInfoProxyById(InfoProxyId.PlayerSearch);
		if (infoProxyById == null)
		{
			return;
		}
		ReadOnlySpan<InfoProxyCommonList.CharacterData> charDataSpan = infoProxyById->CharDataSpan;
		for (int i = 0; i < charDataSpan.Length; i++)
		{
			ref readonly InfoProxyCommonList.CharacterData reference = ref charDataSpan[i];
			CapturedPlayer capturedPlayer = SearchCapture.TryMap(reference.ContentId, reference.NameString, reference.HomeWorld, reference.CurrentWorld, reference.Location, reference.Job, (byte)reference.GrandCompany, reference.FCTagString, (reference.HomeWorld > 0) ? WorldName(reference.HomeWorld) : null);
			if ((object)capturedPlayer != null)
			{
				searched.Add(capturedPlayer);
			}
		}
	}

	private unsafe static ulong ReadLocalContentId(IPlayerCharacter local)
	{
		return ((BattleChara*)local.Address)->ContentId;
	}
}
