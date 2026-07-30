using System;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Echo.Core;
using Echo.Wire;
using Lumina.Excel.Sheets;

namespace Echo.Windows.Tabs;

public sealed class CoverageTab
{
	private readonly Func<EchoApiClient?> _client;

	private readonly IObjectTable _objectTable;

	private readonly IClientState _clientState;

	private readonly IDataManager _dataManager;

	private readonly IPluginLog _log;

	private readonly CachedFetch<ScanTargetsResponse> _targets = new CachedFetch<ScanTargetsResponse>(TimeSpan.FromMinutes(15L));

	private volatile uint _worldId;

	public CoverageTab(Func<EchoApiClient?> client, IObjectTable objectTable, IClientState clientState, IDataManager dataManager, IPluginLog log)
	{
		_client = client;
		_objectTable = objectTable;
		_clientState = clientState;
		_dataManager = dataManager;
		_log = log;
	}

	public void Draw()
	{
		IPlayerCharacter localPlayer = _objectTable.LocalPlayer;
		if (localPlayer == null)
		{
			ImGui.TextDisabled("Log in to a character to see coverage.");
			return;
		}
		uint rowId = localPlayer.CurrentWorld.RowId;
		if (rowId != _worldId)
		{
			_worldId = rowId;
			_targets.Invalidate();
		}
		ScanTargetsResponse scanTargetsResponse = _targets.Get(FetchTargetsAsync);
		if ((object)scanTargetsResponse == null || scanTargetsResponse.WorldId != (int)rowId)
		{
			ImGui.TextDisabled(_targets.Busy ? "Checking..." : "No scan data yet.");
			return;
		}
		DrawHeader(scanTargetsResponse, rowId);
		if (scanTargetsResponse.TargetsRevision < 1)
		{
			return;
		}
		if (scanTargetsResponse.Targets.Count == 0)
		{
			ImGui.TextDisabled("No zone has enough scan data on this world yet. Anywhere you play builds it.");
			return;
		}
		ImGui.Spacing();
		ImGui.TextUnformatted("Best next stops");
		ImGui.SameLine();
		UiHelpers.HelpMarker("Where a visit helps the census most, this week. Counts are approximate and cover whole zones, never individual characters. Updates every 15 minutes.");
		int num = 1;
		foreach (ScanSuggestion item in ScanSuggestions.Build(scanTargetsResponse, rowId))
		{
			if (!(item is WorldSuggestion worldSuggestion))
			{
				if (item is ZoneSuggestion zoneSuggestion)
				{
					bool flag = zoneSuggestion.TerritoryId == _clientState.TerritoryType;
					string text = $"{num}. {TerritoryName((ushort)zoneSuggestion.TerritoryId) ?? $"Zone {zoneSuggestion.TerritoryId}"} - ~{zoneSuggestion.NewPlayers7d:N0} new chars/wk" + (flag ? " (you are here)" : "");
					if (flag)
					{
						ImGui.TextColored(in UiHelpers.Green, text);
					}
					else
					{
						ImGui.TextUnformatted(text);
					}
				}
			}
			else
			{
				double value = worldSuggestion.TheirPct / worldSuggestion.YourPct;
				ImU8String text2 = new ImU8String(21, 2);
				text2.AppendFormatted(num);
				text2.AppendLiteral(". ");
				text2.AppendFormatted(WorldName((uint)worldSuggestion.WorldId) ?? $"World {worldSuggestion.WorldId}");
				text2.AppendLiteral(" - visit this world");
				ImGui.TextUnformatted(text2);
				ImGui.SameLine();
				ImU8String text3 = new ImU8String(21, 1);
				text3.AppendFormatted(value, "0.0");
				text3.AppendLiteral("x your discovery rate");
				ImGui.TextColored(in UiHelpers.Green, text3);
			}
			num++;
		}
		ImGui.Spacing();
		ImU8String label = new ImU8String(16, 2);
		label.AppendLiteral("All zones on ");
		label.AppendFormatted(WorldName(rowId) ?? "this world");
		label.AppendLiteral(" (");
		label.AppendFormatted(scanTargetsResponse.Targets.Count);
		label.AppendLiteral(")");
		if (!ImGui.CollapsingHeader(label) || !ImGui.BeginTable("##echoZones", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY, new Vector2(-1f, 220f)))
		{
			return;
		}
		ImGui.TableSetupColumn("Zone");
		ImGui.TableSetupColumn("New/wk");
		ImGui.TableHeadersRow();
		foreach (ScanTarget item2 in scanTargetsResponse.Targets.OrderByDescending((ScanTarget t) => t.NewPlayers7d))
		{
			ImGui.TableNextColumn();
			ImGui.TextUnformatted(TerritoryName((ushort)item2.TerritoryId) ?? $"Zone {item2.TerritoryId}");
			ImGui.TableNextColumn();
			ImU8String text4 = new ImU8String(1, 1);
			text4.AppendLiteral("~");
			text4.AppendFormatted(item2.NewPlayers7d, "N0");
			ImGui.TextUnformatted(text4);
		}
		ImGui.EndTable();
	}

	private void DrawHeader(ScanTargetsResponse data, uint worldId)
	{
		WorldCompleteness? worldCompleteness = data.DcWorlds.FirstOrDefault((WorldCompleteness w) => w.WorldId == (int)worldId);
		WorldCompleteness worldCompleteness2 = (from w in data.DcWorlds
			where w.WorldId != (int)worldId && w.NoveltyPct.HasValue
			orderby w.NoveltyPct.Value descending
			select w).FirstOrDefault();
		double? num = worldCompleteness?.NoveltyPct;
		object obj;
		if (num.HasValue)
		{
			double valueOrDefault = num.GetValueOrDefault();
			obj = $"{valueOrDefault:0.0}% discovery rate";
		}
		else
		{
			obj = "discovery rate unknown";
		}
		string text = (string)obj;
		string text2 = (WorldName(worldId) ?? "This world") + " · " + text;
		if ((object)worldCompleteness2 != null)
		{
			text2 += $" - thinnest in your DC: {WorldName((uint)worldCompleteness2.WorldId)} {worldCompleteness2.NoveltyPct:0.0}%";
		}
		ImGui.TextDisabled(text2);
	}

	private async Task<ScanTargetsResponse?> FetchTargetsAsync()
	{
		EchoApiClient echoApiClient = _client();
		if (echoApiClient == null)
		{
			return null;
		}
		uint worldId = _worldId;
		try
		{
			return await echoApiClient.GetScanTargetsAsync(worldId, CancellationToken.None);
		}
		catch (Exception exception)
		{
			_log.Error(exception, "scan targets fetch failed");
			return null;
		}
	}

	private string? TerritoryName(ushort id)
	{
		if (id != 0)
		{
			return _dataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(id)?.PlaceName.ValueNullable?.Name.ExtractText();
		}
		return null;
	}

	private string? WorldName(uint id)
	{
		if (id != 0)
		{
			return _dataManager.GetExcelSheet<World>().GetRowOrDefault(id)?.Name.ExtractText();
		}
		return null;
	}
}
