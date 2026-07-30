using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Echo.Core;

namespace Echo.Windows.Tabs;

public sealed class HealthTab
{
	private readonly PluginState _state;

	private readonly SessionTracker _session;

	private readonly HealthLog _health;

	private readonly string _pluginVersion;

	public HealthTab(PluginState state, SessionTracker session, HealthLog health, string pluginVersion)
	{
		_state = state;
		_session = session;
		_health = health;
		_pluginVersion = pluginVersion;
	}

	public void Draw()
	{
		PluginStateSnapshot pluginStateSnapshot = _state.Snapshot();
		SessionSnapshot sessionSnapshot = _session.Snapshot();
		DateTimeOffset utcNow = DateTimeOffset.UtcNow;
		string value;
		Vector4 col;
		if (!pluginStateSnapshot.AwaitingLogin)
		{
			string lastError = pluginStateSnapshot.LastError;
			if (lastError == null)
			{
				if (pluginStateSnapshot.SightingsDropped <= 0)
				{
					if (pluginStateSnapshot.ServerAllowsIngest)
					{
						if (!pluginStateSnapshot.ServerBusy)
						{
							if (!StatusHints.UploadsLookStalled(pluginStateSnapshot, utcNow))
							{
								if (!pluginStateSnapshot.Standby)
								{
									Vector4 green = UiHelpers.Green;
									value = "All systems normal";
									col = green;
								}
								else
								{
									Vector4 amber = UiHelpers.Amber;
									value = "Standby: another game client is running Echo as this character";
									col = amber;
								}
							}
							else
							{
								Vector4 amber2 = UiHelpers.Amber;
								value = "Uploads stalled - check echovault.gg/status";
								col = amber2;
							}
						}
						else
						{
							Vector4 amber3 = UiHelpers.Amber;
							value = "Server busy - sightings queued, uploading as it catches up";
							col = amber3;
						}
					}
					else
					{
						Vector4 amber4 = UiHelpers.Amber;
						value = "Uploads disabled by server (update Echo?)";
						col = amber4;
					}
				}
				else
				{
					Vector4 red = UiHelpers.Red;
					string text = $"{pluginStateSnapshot.SightingsDropped:N0} oldest sightings dropped this session (outbox full)";
					value = text;
					col = red;
				}
			}
			else
			{
				Vector4 red2 = UiHelpers.Red;
				string text = "Upload problem: " + lastError;
				value = text;
				col = red2;
			}
		}
		else
		{
			Vector4 dim = UiHelpers.Dim;
			value = "Logged out - Echo is idle";
			col = dim;
		}
		ImU8String text2 = new ImU8String(2, 1);
		text2.AppendLiteral("● ");
		text2.AppendFormatted(value);
		ImGui.TextColored(in col, text2);
		ImGui.Separator();
		ImGui.TextColored(in UiHelpers.Blue, "Upload pipeline");
		DateTimeOffset? lastUploadAt = pluginStateSnapshot.LastUploadAt;
		object obj;
		if (lastUploadAt.HasValue)
		{
			DateTimeOffset valueOrDefault = lastUploadAt.GetValueOrDefault();
			obj = $" ({(int)(utcNow - valueOrDefault).TotalSeconds}s ago)";
		}
		else
		{
			obj = "";
		}
		string value2 = (string)obj;
		Row("Outbox", $"{pluginStateSnapshot.OutboxDepth} pending");
		lastUploadAt = pluginStateSnapshot.LastUploadAt;
		object value3;
		if (lastUploadAt.HasValue)
		{
			DateTimeOffset valueOrDefault2 = lastUploadAt.GetValueOrDefault();
			value3 = $"{valueOrDefault2.ToLocalTime():HH:mm:ss}{value2}";
		}
		else
		{
			value3 = "never";
		}
		Row("Last upload", (string)value3);
		Row("Session uploaded", $"{sessionSnapshot.SightingsUploaded:N0} sightings");
		Row("Retry state", pluginStateSnapshot.ServerBusy ? "server busy, short retry" : ((pluginStateSnapshot.LastError == null) ? "none" : "backing off, will retry"));
		if (pluginStateSnapshot.SightingsDropped > 0)
		{
			Row("Dropped this session", $"{pluginStateSnapshot.SightingsDropped:N0} sightings (outbox full)");
		}
		ImGui.Separator();
		ImGui.TextColored(in UiHelpers.Blue, "Server");
		Row("Ingest", pluginStateSnapshot.ServerAllowsIngest ? "accepting" : "disabled");
		Row("Plugin version", _pluginVersion);
		ImGui.Separator();
		ImGui.TextColored(in UiHelpers.Blue, "Identity");
		Row("State", pluginStateSnapshot.AwaitingLogin ? "logged out" : (pluginStateSnapshot.Standby ? "standby" : "active"));
		Row("Tier", (pluginStateSnapshot.Registration == RegistrationStatus.Verified) ? "verified · uploads go live instantly" : pluginStateSnapshot.Registration.ToString().ToLowerInvariant());
		ImGui.Separator();
		ImGui.TextColored(in UiHelpers.Blue, "Recent problems");
		IReadOnlyList<HealthEntry> readOnlyList = _health.Entries();
		if (readOnlyList.Count == 0)
		{
			ImGui.TextDisabled("none");
		}
		foreach (HealthEntry item in readOnlyList)
		{
			string text3 = $"{item.At.ToLocalTime():HH:mm:ss} · {item.Description}" + (item.Recovered ? " - recovered" : "");
			if (item.Recovered)
			{
				ImGui.TextDisabled(text3);
			}
			else
			{
				ImGui.TextColored(in UiHelpers.Amber, text3);
			}
		}
		ImGui.Separator();
		if (ImGui.Button("Copy diagnostics"))
		{
			ImGui.SetClipboardText(DiagnosticsReport.Build(_pluginVersion, pluginStateSnapshot, sessionSnapshot, readOnlyList, utcNow));
		}
	}

	private static void Row(string key, string value)
	{
		ImGui.TextDisabled(key);
		ImGui.SameLine(170f);
		ImGui.TextUnformatted(value);
	}
}
