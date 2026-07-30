using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Echo.Core;
using Echo.Wire;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace Echo.Windows.Tabs;

public sealed class SettingsTab
{
	private readonly PluginState _state;

	private readonly Func<EchoApiClient?> _client;

	private readonly IObjectTable _objectTable;

	private readonly IPluginLog _log;

	private readonly Action _saveSettings;

	private string _lodestoneId = "";

	private volatile string _verifyCode = "";

	private volatile string _verifyStatus = "";

	private volatile bool _verifyBusy;

	private volatile string _claimCode = "";

	private long _claimCodeExpiresAtTicks;

	private volatile string _claimStatus = "";

	private volatile bool _claimBusy;

	public SettingsTab(PluginState state, Func<EchoApiClient?> client, IObjectTable objectTable, IPluginLog log, Action saveSettings)
	{
		_state = state;
		_client = client;
		_objectTable = objectTable;
		_log = log;
		_saveSettings = saveSettings;
	}

	public void Draw()
	{
		PluginStateSnapshot pluginStateSnapshot = _state.Snapshot();
		ImGui.TextColored(in UiHelpers.Blue, "Capture");
		bool v = pluginStateSnapshot.CaptureEnabled;
		if (ImGui.Checkbox("Enable capture", ref v))
		{
			_state.SetCaptureEnabled(v);
			_saveSettings();
		}
		bool v2 = pluginStateSnapshot.SocialCaptureEnabled;
		if (ImGui.Checkbox("Capture party/FC/friend lists", ref v2))
		{
			_state.SetSocialCaptureEnabled(v2);
			_saveSettings();
		}
		bool v3 = pluginStateSnapshot.NameCacheCaptureEnabled;
		if (ImGui.Checkbox("Capture Party Finder & lookups", ref v3))
		{
			_state.SetNameCacheCaptureEnabled(v3);
			_saveSettings();
		}
		bool v4 = pluginStateSnapshot.SearchCaptureEnabled;
		if (ImGui.Checkbox("Capture Player Search results", ref v4))
		{
			_state.SetSearchCaptureEnabled(v4);
			_saveSettings();
		}
		bool v5 = pluginStateSnapshot.AutoSearchEnabled;
		if (ImGui.Checkbox("Auto-sweep Player Search (advanced)", ref v5))
		{
			_state.SetAutoSearchEnabled(v5);
			_saveSettings();
		}
		ImGui.SameLine();
		UiHelpers.HelpMarker("Off by default. When on, Echo runs Player Searches for you while you're idle - cycling jobs to find more characters across your world. Because it sends searches to the game server automatically, there's some account risk, so it stays opt-in. Turn it on if you're comfortable with that.");
		bool v6 = pluginStateSnapshot.ContextMenuLinkEnabled;
		if (ImGui.Checkbox("Show 'View on EchoVault' when right-clicking players", ref v6))
		{
			_state.SetContextMenuLinkEnabled(v6);
			_saveSettings();
		}
		ImGui.Separator();
		ImGui.TextColored(in UiHelpers.Blue, "Overlay");
		bool v7 = pluginStateSnapshot.OverlayEnabled;
		if (ImGui.Checkbox("Show session overlay", ref v7))
		{
			_state.SetOverlayEnabled(v7);
			_saveSettings();
		}
		bool v8 = pluginStateSnapshot.OverlayClickThrough;
		if (ImGui.Checkbox("Click-through", ref v8))
		{
			_state.SetOverlayClickThrough(v8);
			_saveSettings();
		}
		ImGui.SameLine();
		UiHelpers.HelpMarker("When on, the overlay ignores the mouse entirely - clicks pass through to the game. Turn off to drag it or right-click it.");
		bool v9 = pluginStateSnapshot.OverlayLocked;
		if (ImGui.Checkbox("Lock overlay position", ref v9))
		{
			_state.SetOverlayLocked(v9);
			_saveSettings();
		}
		ImGui.Separator();
		IPlayerCharacter localPlayer = _objectTable.LocalPlayer;
		string value = ((localPlayer == null) ? "" : (" - " + localPlayer.Name.TextValue));
		ImU8String text = new ImU8String(7, 1);
		text.AppendLiteral("Account");
		text.AppendFormatted(value);
		ImGui.TextColored(in UiHelpers.Blue, text);
		if (pluginStateSnapshot.Registration == RegistrationStatus.Verified)
		{
			ImGui.TextColored(in UiHelpers.Green, "Verified - your uploads go live immediately.");
		}
		else
		{
			ImGui.TextUnformatted("Verify your character (optional)");
			ImGui.SameLine();
			UiHelpers.HelpMarker("Verification links your character's Lodestone profile to prove ownership. Verified uploads go live immediately instead of waiting for corroboration. Free-trial characters have no Lodestone profile and cannot verify. Your ID is the number in your Lodestone page URL: na.finalfantasyxiv.com/lodestone/character/<YOUR ID>/");
			ImGui.InputText("Lodestone character ID", ref _lodestoneId, 20);
			if (_verifyBusy)
			{
				ImGui.TextUnformatted("Working...");
			}
			else
			{
				if (ImGui.Button("1. Get verification code"))
				{
					_ = StartVerifyAsync();
				}
				if (_verifyCode.Length > 0)
				{
					ImU8String text2 = new ImU8String(39, 1);
					text2.AppendLiteral("Code: ");
					text2.AppendFormatted(_verifyCode);
					text2.AppendLiteral("  (paste into your Lodestone bio)");
					ImGui.TextUnformatted(text2);
					if (ImGui.Button("2. I saved it - verify now"))
					{
						_ = CompleteVerifyAsync();
					}
				}
			}
			if (_verifyStatus.Length > 0)
			{
				ImGui.TextUnformatted(_verifyStatus);
			}
		}
		ImGui.Separator();
		DrawClaimSection(pluginStateSnapshot);
	}

	private void DrawClaimSection(PluginStateSnapshot snap)
	{
		ImGui.TextUnformatted("Claim this character on echovault.gg");
		ImGui.SameLine();
		UiHelpers.HelpMarker("Minting a code claims this character on echovault.gg so you can manage its privacy settings. Enter the code at echovault.gg/me within 10 minutes. Works for free-trial characters too. Minting a new code replaces any earlier one.");
		if (snap.Registration == RegistrationStatus.Verified)
		{
			ImGui.TextUnformatted("Lodestone-verified characters get full ownership on the site automatically.");
		}
		if (_claimBusy)
		{
			ImGui.TextUnformatted("Working...");
		}
		else if (ImGui.Button("Get claim code"))
		{
			_ = StartClaimAsync();
		}
		DateTimeOffset dateTimeOffset = new DateTimeOffset(Interlocked.Read(in _claimCodeExpiresAtTicks), TimeSpan.Zero);
		if (_claimCode.Length > 0 && dateTimeOffset > DateTimeOffset.UtcNow)
		{
			string buf = _claimCode;
			ImGui.SetNextItemWidth(120f);
			ImGui.InputText("##echoClaimCode", ref buf, 16, ImGuiInputTextFlags.ReadOnly);
			ImGui.SameLine();
			if (ImGui.Button("Copy"))
			{
				ImGui.SetClipboardText(_claimCode);
			}
			TimeSpan value = dateTimeOffset - DateTimeOffset.UtcNow;
			ImU8String text = new ImU8String(42, 1);
			text.AppendLiteral("Enter it at echovault.gg/me - expires in ");
			text.AppendFormatted(value, "m\\:ss");
			text.AppendLiteral(".");
			ImGui.TextUnformatted(text);
		}
		if (_claimStatus.Length > 0)
		{
			ImGui.TextUnformatted(_claimStatus);
		}
	}

	private async Task StartClaimAsync()
	{
		EchoApiClient echoApiClient = _client();
		if (echoApiClient == null)
		{
			_claimStatus = "Echo is not active in this window yet - try again in a moment.";
			return;
		}
		_claimBusy = true;
		try
		{
			IPlayerCharacter localPlayer = _objectTable.LocalPlayer;
			if (localPlayer == null)
			{
				_claimStatus = "Log in to a character first.";
				return;
			}
			ulong num = ReadContentId(localPlayer);
			string textValue = localPlayer.Name.TextValue;
			uint rowId = localPlayer.HomeWorld.RowId;
			if (num == 0L)
			{
				_claimStatus = "Could not read the character id - try again in a moment.";
				return;
			}
			LinkStartResult linkStartResult = await echoApiClient.LinkStartAsync(new LinkStartRequest(2, num, textValue, rowId), CancellationToken.None);
			LinkStartResponse response = linkStartResult.Response;
			if ((object)response != null)
			{
				_claimCode = response.Code;
				Interlocked.Exchange(ref _claimCodeExpiresAtTicks, response.ExpiresAt.UtcTicks);
				_claimStatus = "";
			}
			else
			{
				_claimCode = "";
				_claimStatus = Capitalize(LinkClaimMessages.Describe(linkStartResult.Error));
			}
		}
		catch (Exception exception)
		{
			_log.Error(exception, "claim code mint failed");
			_claimStatus = "Error getting a claim code.";
		}
		finally
		{
			_claimBusy = false;
		}
	}

	private static string Capitalize(string s)
	{
		if (s.Length <= 0)
		{
			return s;
		}
		return char.ToUpperInvariant(s[0]) + s.Substring(1);
	}

	private unsafe static ulong ReadContentId(IPlayerCharacter local)
	{
		return ((BattleChara*)local.Address)->ContentId;
	}

	private async Task StartVerifyAsync()
	{
		EchoApiClient echoApiClient = _client();
		if (echoApiClient == null)
		{
			_verifyStatus = "Echo is not active in this window yet - try again in a moment.";
			return;
		}
		_verifyBusy = true;
		try
		{
			IPlayerCharacter localPlayer = _objectTable.LocalPlayer;
			if (localPlayer == null)
			{
				_verifyStatus = "Log in to a character first.";
				return;
			}
			ulong num = ReadContentId(localPlayer);
			if (num == 0L)
			{
				_verifyStatus = "Log in to a character first.";
				return;
			}
			string textValue = localPlayer.Name.TextValue;
			string homeWorldName = localPlayer.HomeWorld.Value.Name.ExtractText();
			string text = _lodestoneId.Trim();
			if (text.Length == 0 || !text.All(char.IsAsciiDigit))
			{
				_verifyStatus = "Enter your numeric Lodestone character ID first (the number in your Lodestone profile URL). Digits only.";
				return;
			}
			VerifyStartResult verifyStartResult = await echoApiClient.VerifyStartAsync(new VerifyStartRequest(2, text, textValue, homeWorldName, num), CancellationToken.None);
			VerifyStartResponse response = verifyStartResult.Response;
			if ((object)response == null)
			{
				_verifyStatus = VerifyMessages.DescribeStartError(verifyStartResult.Error);
				return;
			}
			_verifyCode = response.Code;
			_verifyStatus = "";
		}
		catch (Exception exception)
		{
			_log.Error(exception, "verify start failed");
			_verifyStatus = "Error starting verification.";
		}
		finally
		{
			_verifyBusy = false;
		}
	}

	private async Task CompleteVerifyAsync()
	{
		EchoApiClient echoApiClient = _client();
		if (echoApiClient == null)
		{
			_verifyStatus = "Echo is not active in this window yet - try again in a moment.";
			return;
		}
		_verifyBusy = true;
		try
		{
			VerifyCompleteResponse verifyCompleteResponse = await echoApiClient.VerifyCompleteAsync(CancellationToken.None);
			if ((object)verifyCompleteResponse != null && verifyCompleteResponse.Verified)
			{
				_state.SetRegistration(RegistrationStatus.Verified);
				_verifyStatus = "Verified! Your uploads go live immediately now.";
				_verifyCode = "";
			}
			else
			{
				_verifyStatus = "Not verified: " + VerifyMessages.DescribeReason(verifyCompleteResponse?.Reason);
			}
		}
		catch (Exception exception)
		{
			_log.Error(exception, "verify complete failed");
			_verifyStatus = "Error completing verification.";
		}
		finally
		{
			_verifyBusy = false;
		}
	}
}
