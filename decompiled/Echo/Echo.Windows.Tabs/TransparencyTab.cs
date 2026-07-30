using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Plugin.Services;
using Echo.Core;

namespace Echo.Windows.Tabs;

public sealed class TransparencyTab
{
	private const string ExpandedDiagnosticsWarning = "Expanded diagnostics shares exact character names, content IDs, positions, payloads, and signing traces with every plugin subscribed to Echo's IPC until Echo reloads. Installed plugins may save this data. API keys, HMAC secrets, session tokens, claim codes, and verification codes remain redacted.";

	private const string IpcConsumerExample = """
var snapshot = pluginInterface
    .GetIpcSubscriber<string>("Echo.Transparency.v1.GetSnapshot")
    .InvokeFunc();
var page = pluginInterface
    .GetIpcSubscriber<long, int, string>("Echo.Transparency.v1.GetEvents")
    .InvokeFunc(0, 100);
var stream = pluginInterface
    .GetIpcSubscriber<string, object?>("Echo.Transparency.v1.Event");
stream.Subscribe(json => pluginLog.Information("Echo: {Json}", json));
""";

	private readonly TransparencyJournal _journal;

	private readonly TransparencySnapshotCache _snapshotCache;

	private readonly TransparencyExposureState _exposure;

	private readonly TransparencyProjector _projector;

	private readonly IPluginLog _log;

	private readonly FileDialogManager _fileDialogs = new FileDialogManager();

	private readonly TransparencyViewState _view = new TransparencyViewState();

	private string _search = "";

	private string _category = "";

	private string _source = "";

	private string _outcome = "";

	private long? _selectedSequence;

	private string _status = "";

	private TransparencyDiagnosticsMode _exportMode = TransparencyDiagnosticsMode.Restricted;

	public TransparencyTab(
		TransparencyJournal journal,
		TransparencySnapshotCache snapshotCache,
		TransparencyExposureState exposure,
		TransparencyProjector projector,
		IPluginLog log)
	{
		_journal = journal;
		_snapshotCache = snapshotCache;
		_exposure = exposure;
		_projector = projector;
		_log = log;
	}

	public void Draw()
	{
		_fileDialogs.Draw();
		TransparencyDiagnosticsMode mode = _exposure.Mode;
		TransparencySnapshot snapshot = _projector.ProjectSnapshot(_snapshotCache.Read(), mode);
		IReadOnlyList<TransparencyEvent> events = ReadEvents(mode);

		ImGui.TextColored(in UiHelpers.Blue, "Transparency");
		ImGui.TextWrapped("A read-only view of capture, queuing, signing metadata, and network activity. Credential values and authorization headers are always redacted.");
		DrawDiagnosticsModeControl(mode);
		DrawSummary(snapshot);
		ImGui.Spacing();
		DrawFilters(events);
		DrawControls(_journal.SnapshotStats(), mode);

		_view.Search = _search;
		_view.Category = _category;
		_view.Source = _source;
		_view.Outcome = _outcome;
		IReadOnlyList<TransparencyEvent> filtered = _view.Filter(events);
		DrawEventTable(filtered);
		DrawDetails(events);
		DrawIpcReference();

		if (_status.Length > 0)
		{
			ImGui.TextWrapped(_status);
		}
		DrawExpandedDiagnosticsConfirmation();
		DrawClearConfirmation();
	}

	private void DrawDiagnosticsModeControl(TransparencyDiagnosticsMode mode)
	{
		bool expanded = mode == TransparencyDiagnosticsMode.Expanded;
		TransparencyDiagnosticsMode displayedMode = mode;
		if (ImGui.Checkbox("Expanded diagnostics", ref expanded))
		{
			if (expanded)
			{
				_exposure.RequestEnable();
				ImGui.OpenPopup("Enable expanded diagnostics?");
			}
			else if (_exposure.DisableExpanded())
			{
				displayedMode = TransparencyDiagnosticsMode.Restricted;
				RecordUi(
					"diagnostics-mode",
					"changed",
					"Expanded diagnostics disabled.",
					new { previousMode = "expanded", nextMode = "restricted" });
			}
		}
		ImGui.SameLine();
		ImGui.TextDisabled($"Mode: {ModeName(displayedMode)}");
	}

	private void DrawExpandedDiagnosticsConfirmation()
	{
		if (!ImGui.BeginPopupModal("Enable expanded diagnostics?"))
		{
			return;
		}

		ImGui.TextWrapped(ExpandedDiagnosticsWarning);
		if (ImGui.Button("Enable until reload"))
		{
			if (_exposure.ConfirmEnable())
			{
				RecordUi(
					"diagnostics-mode",
					"changed",
					"Expanded diagnostics enabled until reload.",
					new { previousMode = "restricted", nextMode = "expanded" });
			}
			ImGui.CloseCurrentPopup();
		}
		ImGui.SameLine();
		if (ImGui.Button("Cancel"))
		{
			_exposure.CancelEnable();
			ImGui.CloseCurrentPopup();
		}
		ImGui.EndPopup();
	}

	private static void DrawSummary(TransparencySnapshot snapshot)
	{
		if (!ImGui.BeginTable("##echoTransparencySummary", 4, ImGuiTableFlags.SizingStretchSame))
		{
			return;
		}

		SummaryCell("Phase", snapshot.Phase);
		SummaryCell("Capture", snapshot.Capture.CaptureEnabled ? "enabled" : "disabled");
		SummaryCell("Tier", snapshot.Identity.Tier ?? snapshot.Identity.Registration);
		SummaryCell("Outbox", $"{snapshot.Outbox.Count:N0} / {FormatBytes(snapshot.Outbox.Bytes)}");
		SummaryCell("Last upload", snapshot.Upload.LastUploadAt?.ToLocalTime().ToString("HH:mm:ss") ?? "never");
		SummaryCell("Ingest", snapshot.Upload.ServerAllowsIngest ? "accepting" : "disabled");
		SummaryCell("Events", snapshot.Journal.RetainedCount.ToString("N0"));
		SummaryCell("Evicted", snapshot.Journal.EvictedEvents.ToString("N0"));
		ImGui.EndTable();

		if (snapshot.Identity.UploaderId != null)
		{
			ImGui.TextDisabled("Uploader ID");
			ImGui.SameLine(110f);
			ImGui.TextUnformatted(snapshot.Identity.UploaderId);
		}
		if (snapshot.Upload.LastError != null)
		{
			ImGui.TextColored(in UiHelpers.Amber, $"Last error: {snapshot.Upload.LastError}");
		}
	}

	private static void SummaryCell(string label, string value)
	{
		ImGui.TableNextColumn();
		ImGui.TextDisabled(label);
		ImGui.TextUnformatted(value);
	}

	private void DrawControls(TransparencyJournalStats journal, TransparencyDiagnosticsMode mode)
	{
		bool paused = _view.Paused;
		if (ImGui.Checkbox("Pause view", ref paused))
		{
			_view.SetPaused(paused, journal);
			RecordUi("pause", "changed", paused ? "Transparency view paused." : "Transparency view resumed.", new { paused });
		}
		ImGui.SameLine();
		if (ImGui.Button("Export JSONL"))
		{
			_exportMode = mode;
			_fileDialogs.SaveFileDialog(
				"Export Echo transparency journal",
				".jsonl",
				$"echo-transparency-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.jsonl",
				"jsonl",
				ExportFinished);
		}
		ImGui.SameLine();
		if (ImGui.Button("Clear journal"))
		{
			ImGui.OpenPopup("Clear transparency journal?");
		}
	}

	private void DrawFilters(IReadOnlyList<TransparencyEvent> events)
	{
		ImGui.SetNextItemWidth(-1f);
		ImGui.InputTextWithHint("##transparencySearch", "Search events", ref _search, 128);
		if (ImGui.BeginTable("##transparencyFilters", 3, ImGuiTableFlags.SizingStretchSame))
		{
			DrawFilterCombo("Category", ref _category, events.Select(value => value.Category));
			DrawFilterCombo("Source", ref _source, events.Where(value => value.Source != null).Select(value => value.Source!));
			DrawFilterCombo("Outcome", ref _outcome, events.Select(value => value.Outcome));
			ImGui.EndTable();
		}
	}

	private static void DrawFilterCombo(string label, ref string value, IEnumerable<string> choices)
	{
		ImGui.TableNextColumn();
		ImGui.TextDisabled(label);
		ImGui.SetNextItemWidth(-1f);
		string preview = value.Length == 0 ? "All" : value;
		if (!ImGui.BeginCombo($"##transparency{label}", preview))
		{
			return;
		}

		if (ImGui.Selectable("All", value.Length == 0))
		{
			value = "";
		}
		foreach (string choice in choices.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
		{
			if (ImGui.Selectable(choice, string.Equals(value, choice, StringComparison.OrdinalIgnoreCase)))
			{
				value = choice;
			}
		}
		ImGui.EndCombo();
	}

	private void DrawEventTable(IReadOnlyList<TransparencyEvent> events)
	{
		ImGui.TextDisabled($"{events.Count:N0} matching events · chronological");
		ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingFixedFit;
		if (!ImGui.BeginTable("##echoTransparencyEvents", 6, flags, new Vector2(-1f, 230f)))
		{
			return;
		}

		ImGui.TableSetupColumn("#", ImGuiTableColumnFlags.WidthFixed, 55f);
		ImGui.TableSetupColumn("UTC", ImGuiTableColumnFlags.WidthFixed, 82f);
		ImGui.TableSetupColumn("Category", ImGuiTableColumnFlags.WidthFixed, 92f);
		ImGui.TableSetupColumn("Operation", ImGuiTableColumnFlags.WidthFixed, 110f);
		ImGui.TableSetupColumn("Outcome", ImGuiTableColumnFlags.WidthFixed, 82f);
		ImGui.TableSetupColumn("Summary", ImGuiTableColumnFlags.WidthStretch, 280f);
		ImGui.TableHeadersRow();
		foreach (TransparencyEvent item in events)
		{
			ImGui.TableNextRow();
			ImGui.TableNextColumn();
			bool selected = _selectedSequence == item.Sequence;
			if (ImGui.Selectable(item.Sequence.ToString(), selected, ImGuiSelectableFlags.SpanAllColumns))
			{
				_selectedSequence = item.Sequence;
			}
			ImGui.TableNextColumn();
			ImGui.TextUnformatted(item.TimestampUtc.ToString("HH:mm:ss.fff"));
			ImGui.TableNextColumn();
			ImGui.TextUnformatted(item.Category);
			ImGui.TableNextColumn();
			ImGui.TextUnformatted(item.Operation);
			ImGui.TableNextColumn();
			ImGui.TextUnformatted(item.Outcome);
			ImGui.TableNextColumn();
			ImGui.TextUnformatted(item.Summary);
		}
		ImGui.EndTable();
	}

	private void DrawDetails(IReadOnlyList<TransparencyEvent> events)
	{
		TransparencyEvent? selected = _selectedSequence.HasValue
			? events.FirstOrDefault(value => value.Sequence == _selectedSequence.Value)
			: null;
		ImGui.BeginDisabled(selected == null);
		if (ImGui.Button("Copy selected JSON") && selected != null)
		{
			ImGui.SetClipboardText(TransparencyJson.Serialize(selected));
			RecordUi("copy-event", "ok", "Selected transparency event copied as JSON.", new { selected.Sequence });
		}
		ImGui.EndDisabled();
		if (selected == null)
		{
			ImGui.TextDisabled("Select an event to inspect its redacted JSON.");
			return;
		}

		string json = TransparencyJson.SerializeIndented(selected);
		ImGui.InputTextMultiline("##echoTransparencyDetails", ref json, 262144, new Vector2(-1f, 150f), ImGuiInputTextFlags.ReadOnly);
	}

	private static void DrawIpcReference()
	{
		if (!ImGui.CollapsingHeader("IPC reference"))
		{
			return;
		}

		ImGui.TextWrapped("IPC lets one installed Dalamud plugin communicate with another inside the same game process. A separate plugin must deliberately call or subscribe to Echo's named channels. Echo returns JSON text so the receiving plugin can display, analyze, or save it.");
		ImGui.Spacing();
		ImGui.TextUnformatted($"{TransparencyIpcBridge.GetCapabilitiesChannel} · () -> schema JSON");
		ImGui.TextWrapped("Describes the available channels, retention limits, diagnostic mode, and redaction rules.");
		ImGui.TextUnformatted($"{TransparencyIpcBridge.GetSnapshotChannel} · () -> current snapshot JSON");
		ImGui.TextWrapped("Returns Echo's current capture, registration tier, queue, upload, and journal state.");
		ImGui.TextUnformatted($"{TransparencyIpcBridge.GetEventsChannel} · (long afterSequence, int limit) -> page JSON");
		ImGui.TextWrapped("Returns retained historical activity after a sequence number, up to the requested page limit.");
		ImGui.TextUnformatted($"{TransparencyIpcBridge.EventChannel} · event(string eventJson)");
		ImGui.TextWrapped("Publishes new projected activity as it happens.");
		ImGui.TextUnformatted($"{TransparencyIpcBridge.OpenUiChannel} · () -> opens this local tab");
		ImGui.TextWrapped("Opens this local Transparency tab. The OpenUi action cannot enable expanded diagnostics.");
		ImGui.Spacing();
		ImGui.TextWrapped("Restricted mode is the default. It hides exact character identity, uploader descriptors, positions, payload bodies, sightings, and signing traces while keeping operational status visible.");
		ImGui.TextWrapped("Expanded mode reveals exact non-secret game and operational data until Echo reloads. Every subscribed plugin can receive it and can save data it receives, so turning expanded mode off cannot erase copies already retained elsewhere.");
		ImGui.TextWrapped("IPC cannot upload sightings, change Echo settings, enable expanded diagnostics, or retrieve permanently redacted API keys, HMAC secrets, session tokens, authorization headers, claim codes, or verification codes.");
		ImGui.TextWrapped("Retention: 5,000 events, 64 MiB of details, and at most 500 events per page. Oldest events are evicted first.");
		ImGui.TextWrapped("Credential fingerprints are SHA-256 descriptors used to compare stored credentials without exposing the reusable secret itself.");
		ImGui.TextDisabled("Example: GetEvents(0, 100) returns the first retained page; continue from the final returned event's sequence.");
		if (ImGui.Button("Copy C# consumer example"))
		{
			ImGui.SetClipboardText(IpcConsumerExample);
		}
		string example = IpcConsumerExample;
		ImGui.InputTextMultiline("##echoTransparencyIpcExample", ref example, 4096, new Vector2(-1f, 140f), ImGuiInputTextFlags.ReadOnly);
	}

	private void DrawClearConfirmation()
	{
		if (!ImGui.BeginPopupModal("Clear transparency journal?"))
		{
			return;
		}

		ImGui.TextWrapped("This removes all retained in-memory transparency events. It does not delete the upload outbox or change capture.");
		if (ImGui.Button("Clear retained events"))
		{
			int removed = _journal.Clear();
			_selectedSequence = null;
			RecordUi("clear", "ok", "Transparency journal cleared by the user.", new { removed });
			_status = $"Cleared {removed:N0} retained events.";
			ImGui.CloseCurrentPopup();
		}
		ImGui.SameLine();
		if (ImGui.Button("Cancel"))
		{
			ImGui.CloseCurrentPopup();
		}
		ImGui.EndPopup();
	}

	private IReadOnlyList<TransparencyEvent> ReadEvents(TransparencyDiagnosticsMode mode)
	{
		var result = new List<TransparencyEvent>();
		long cursor = 0;
		while (true)
		{
			TransparencyPage page = _journal.GetEvents(cursor, TransparencyJournal.MaxPageSize);
			result.AddRange(page.Events.Select(item => _projector.ProjectEvent(item, mode)));
			if (!page.HasMore || page.Events.Count == 0)
			{
				return result;
			}
			cursor = page.Events[^1].Sequence;
		}
	}

	private void ExportFinished(bool success, string path)
	{
		if (!success)
		{
			_status = "Export cancelled.";
			return;
		}

		try
		{
			string contents = TransparencyExport.ToJsonLines(_journal, _projector, _exportMode);
			File.WriteAllText(path, contents);
			int exported = contents.Count(value => value == '\n');
			_status = $"Exported {exported:N0} events to {path}.";
			RecordUi("export", "ok", "Transparency journal exported as JSONL.", new { exported });
		}
		catch (Exception exception)
		{
			_log.Error(exception, "transparency journal export failed");
			_status = $"Export failed: {exception.Message}";
			RecordUi("export", "error", "Transparency journal export failed.", new
			{
				exceptionType = exception.GetType().FullName,
				exception.Message
			});
		}
	}

	private void RecordUi(string operation, string outcome, string summary, object details)
	{
		_journal.Record(new TransparencyEventDraft(
			"ui",
			operation,
			"local",
			outcome,
			"transparency-tab",
			summary,
			TransparencyJson.ToElement(details)));
	}

	private static string FormatBytes(long bytes)
	{
		if (bytes >= 1024L * 1024L)
		{
			return $"{bytes / (1024d * 1024d):0.0} MiB";
		}
		if (bytes >= 1024L)
		{
			return $"{bytes / 1024d:0.0} KiB";
		}
		return $"{bytes} B";
	}

	private static string ModeName(TransparencyDiagnosticsMode mode) =>
		mode == TransparencyDiagnosticsMode.Expanded ? "expanded" : "restricted";
}
