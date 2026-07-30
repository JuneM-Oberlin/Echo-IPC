using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Gui.PartyFinder.Types;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using Echo.Core;
using Echo.Wire;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace Echo;

internal sealed class NameCacheCollector(IFramework framework, IPartyFinderGui partyFinder, IContextMenu contextMenu, IObjectTable objectTable, CaptureEngine nameCacheEngine, Outbox outbox, PluginState state, IPluginLog log, ITransparencySink? transparency = null) : IDisposable
{
	private readonly ConcurrentQueue<CapturedPlayer> _queue = new ConcurrentQueue<CapturedPlayer>();

	public void Enable()
	{
		partyFinder.ReceiveListing += OnListing;
		contextMenu.OnMenuOpened += OnMenuOpened;
		framework.Update += OnUpdate;
	}

	public void Dispose()
	{
		partyFinder.ReceiveListing -= OnListing;
		contextMenu.OnMenuOpened -= OnMenuOpened;
		framework.Update -= OnUpdate;
	}

	private void OnListing(IPartyFinderListing listing, IPartyFinderListingEventArgs args)
	{
		try
		{
			if (Enabled() && listing.ContentId != 0L)
			{
				_queue.Enqueue(new CapturedPlayer(listing.ContentId, listing.Name.TextValue, listing.HomeWorld.RowId, 0u, 0, 0f, 0f, 0f, 0, 0, null, null, "namecache", 0uL, 0, 0, null, 0uL, 0uL, null, 0, 0, listing.RawDuty));
			}
		}
		catch (Exception exception)
		{
			log.Verbose(exception, "Echo PF capture failed");
		}
	}

	private void OnMenuOpened(IMenuOpenedArgs args)
	{
		try
		{
			if (!(args.Target is MenuTargetDefault { TargetContentId: not 0uL } menuTargetDefault) || menuTargetDefault.TargetName.Length == 0)
			{
				return;
			}
			if (state.Snapshot().ContextMenuLinkEnabled)
			{
				string url = ProfileLink.For(menuTargetDefault.TargetHomeWorld.RowId, menuTargetDefault.TargetName);
				args.AddMenuItem(new MenuItem
				{
					Name = "View on EchoVault",
					OnClicked = delegate
					{
						Util.OpenLink(url);
					}
				});
			}
			if (Enabled())
			{
				_queue.Enqueue(new CapturedPlayer(menuTargetDefault.TargetContentId, menuTargetDefault.TargetName, menuTargetDefault.TargetHomeWorld.RowId, 0u, 0, 0f, 0f, 0f, 0, 0, null, null, "namecache", 0uL, 0, 0, null, 0uL, 0uL, null, 0, 0, 0));
			}
		}
		catch (Exception exception)
		{
			log.Verbose(exception, "Echo context-menu capture failed");
		}
	}

	private bool Enabled()
	{
		PluginStateSnapshot pluginStateSnapshot = state.Snapshot();
		if (pluginStateSnapshot.CaptureEnabled && pluginStateSnapshot.NameCacheCaptureEnabled)
		{
			return pluginStateSnapshot.ServerAllowsIngest;
		}
		return false;
	}

	private void OnUpdate(IFramework _)
	{
		try
		{
			if (_queue.IsEmpty)
			{
				return;
			}
			IPlayerCharacter localPlayer = objectTable.LocalPlayer;
			if (localPlayer == null)
			{
				return;
			}
			ulong localContentId = ReadLocalContentId(localPlayer);
			List<CapturedPlayer> list = new List<CapturedPlayer>();
			CapturedPlayer result;
			while (list.Count < 50 && _queue.TryDequeue(out result))
			{
				list.Add(result);
			}
			ReporterSelf reporter = state.Snapshot().Reporter;
			IReadOnlyList<Sighting> accepted = nameCacheEngine.Process(list, localContentId, DateTimeOffset.UtcNow, reporter);
			foreach (Sighting item in accepted)
			{
				outbox.Append(JsonSerializer.Serialize(item, WireJson.Options));
			}
			Record("name-cache-sweep", "ok", "Name-cache collector drain completed.", new
			{
				observed = list.Count,
				accepted = accepted.Count,
				reporter
			});
		}
		catch (Exception exception)
		{
			log.Verbose(exception, "Echo namecache drain failed");
			Record("name-cache-sweep", "error", "Name-cache collection failed.", new
			{
				exceptionType = exception.GetType().FullName,
				exception.Message
			});
		}
	}

	private void Record(string operation, string outcome, string summary, object details)
	{
		(transparency ?? TransparencySink.None).Record(new TransparencyEventDraft(
			"collector", operation, "capture", outcome, "name-cache", summary, TransparencyJson.ToElement(details)));
	}

	private unsafe static ulong ReadLocalContentId(IPlayerCharacter local)
	{
		return ((BattleChara*)local.Address)->ContentId;
	}
}
