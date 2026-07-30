using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Echo.Core;
using Echo.Windows;
using Echo.Windows.Tabs;
using Echo.Wire;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace Echo;

public sealed class Plugin : IDalamudPlugin, IDisposable
{
	private const string Command = "/echovault";

	private const string ServerBaseUrl = "https://echovault.gg";

	internal const string PluginVersion = "0.8.1";

	private readonly ICommandManager _commands;

	private readonly WindowSystem _windows = new WindowSystem("Echo");

	private readonly MainWindow _mainWindow;

	private readonly TransparencyJournal _transparency = new TransparencyJournal();

	private readonly TransparencySnapshotCache _transparencySnapshot = new TransparencySnapshotCache(PluginVersion);

	private readonly TransparencyExposureState _transparencyExposure;

	private readonly TransparencyProjector _transparencyProjector;

	private readonly TransparencyIpcBridge _transparencyIpc;

	private readonly OverlayWindow _overlayWindow;

	private readonly HttpClient _http;

	private readonly CancellationTokenSource _cts = new CancellationTokenSource();

	private readonly IDalamudPluginInterface _pluginInterface;

	private readonly IChatGui _chat;

	private readonly IPluginLog _log;

	private EchoApiClient? _client;

	private readonly IFramework _framework;

	private readonly IObjectTable _objectTable;

	private readonly IClientState _clientState;

	private readonly IPartyList _partyList;

	private readonly IDataManager _dataManager;

	private readonly IPartyFinderGui _partyFinderGui;

	private readonly IContextMenu _contextMenu;

	private readonly ICondition _condition;

	private readonly string _configDir;

	private readonly SettingsStore _settingsStore;

	private readonly IdentitySupervisor _supervisor;

	private PersistedSettings _lastSavedSettings;

	private KeyStore? _keyStore;

	private BackoffPolicy? _backoff;

	private InstanceLock? _instanceLock;

	private CancellationTokenSource? _sessionCts;

	private volatile bool _disposed;

	private ObjectTableSweeper? _sweeper;

	private SocialCollector? _social;

	private NameCacheCollector? _nameCache;

	private SearchSweeper? _searchSweeper;

	private Task? _drainTask;

	private long _lastDroppedLogged;

	private DateTimeOffset _lastDroppedLogAt = DateTimeOffset.MinValue;

	private DateTimeOffset _lastTransparencySnapshotAt = DateTimeOffset.MinValue;

	internal PluginState State { get; } = new PluginState();

	internal SessionTracker Session { get; } = new SessionTracker();

	internal HealthLog Health { get; } = new HealthLog();

	internal CaptureEngine Engine { get; private set; } = new CaptureEngine();

	internal CaptureEngine SocialEngine { get; private set; } = new CaptureEngine(TimeSpan.FromMinutes(15L));

	internal CaptureEngine SearchEngine { get; private set; } = new CaptureEngine();

	internal CaptureEngine NameCacheEngine { get; private set; } = new CaptureEngine();

	internal Outbox? Outbox { get; private set; }

	public Plugin(IDalamudPluginInterface pluginInterface, ICommandManager commands, IFramework framework, IObjectTable objectTable, IClientState clientState, IPartyList partyList, IDataManager dataManager, IPartyFinderGui partyFinderGui, IContextMenu contextMenu, ICondition condition, IChatGui chatGui, IPluginLog log)
	{
		_pluginInterface = pluginInterface;
		_commands = commands;
		_chat = chatGui;
		_log = log;
		_framework = framework;
		_objectTable = objectTable;
		_clientState = clientState;
		_partyList = partyList;
		_dataManager = dataManager;
		_partyFinderGui = partyFinderGui;
		_contextMenu = contextMenu;
		_condition = condition;
		_transparencyExposure = new TransparencyExposureState();
		_transparencyProjector = new TransparencyProjector(_transparencyExposure);
		_configDir = pluginInterface.GetPluginConfigDirectory();
		_http = new HttpClient
		{
			BaseAddress = new Uri("https://echovault.gg")
		};
		_settingsStore = new SettingsStore(Path.Combine(_configDir, "settings.json"));
		PersistedSettings persistedSettings = _settingsStore.Load();
		_lastSavedSettings = persistedSettings;
		State.SetCaptureEnabled(persistedSettings.CaptureEnabled);
		State.SetSocialCaptureEnabled(persistedSettings.SocialCaptureEnabled);
		State.SetNameCacheCaptureEnabled(persistedSettings.NameCacheCaptureEnabled);
		State.SetSearchCaptureEnabled(persistedSettings.SearchCaptureEnabled);
		State.SetContextMenuLinkEnabled(persistedSettings.ContextMenuLinkEnabled);
		State.SetAutoSearchEnabled(persistedSettings.AutoSearchEnabled);
		State.SetOverlayEnabled(persistedSettings.OverlayEnabled);
		State.SetOverlayClickThrough(persistedSettings.OverlayClickThrough);
		State.SetOverlayLocked(persistedSettings.OverlayLocked);
		CachedFetch<ScannerStatsResponse> stats = new CachedFetch<ScannerStatsResponse>(TimeSpan.FromMinutes(15L));
		DashboardTab dashboardTab = new DashboardTab(State, Session, stats, () => _client, objectTable, log, delegate
		{
			_mainWindow.OpenTab(MainTab.Settings);
		}, SaveSettings);
		HowItWorksTab howItWorksTab = new HowItWorksTab();
		ProgressTab progressTab = new ProgressTab(stats, () => _client, log);
		CoverageTab coverageTab = new CoverageTab(() => _client, objectTable, clientState, dataManager, log);
		HealthTab healthTab = new HealthTab(State, Session, Health, "0.8.1");
		TransparencyTab transparencyTab = new TransparencyTab(
			_transparency,
			_transparencySnapshot,
			_transparencyExposure,
			_transparencyProjector,
			log);
		SettingsTab settingsTab = new SettingsTab(State, () => _client, objectTable, log, SaveSettings);
		_mainWindow = new MainWindow(new List<(MainTab, string, Action)>
		{
			(MainTab.Dashboard, "Dashboard", dashboardTab.Draw),
			(MainTab.HowItWorks, "How it works", howItWorksTab.Draw),
			(MainTab.Progress, "Progress", progressTab.Draw),
			(MainTab.Coverage, "Coverage", coverageTab.Draw),
			(MainTab.Health, "Health", healthTab.Draw),
			(MainTab.Transparency, "Transparency", transparencyTab.Draw),
			(MainTab.Settings, "Settings", settingsTab.Draw)
		}, delegate(MainTab tab)
		{
			Record("ui", "tab-open", "local", "ok", "Echo tab opened.", new { tab = tab.ToString() });
		});
		_transparencyIpc = new TransparencyIpcBridge(
			new DalamudTransparencyCallGates(pluginInterface),
			_transparency,
			_transparencySnapshot,
			_transparencyProjector,
			delegate { _mainWindow.OpenTab(MainTab.Transparency); },
			delegate(Exception exception) { _log.Error(exception, "transparency IPC delivery failed"); });
		Record("ipc", "register", "loaded", "ok", "Transparency IPC channels registered.", new
		{
			channels = TransparencyCapabilities.Create().Endpoints
		});
		_windows.AddWindow(_mainWindow);
		_overlayWindow = new OverlayWindow(State, Session, delegate
		{
			_mainWindow.IsOpen = true;
		});
		_windows.AddWindow(_overlayWindow);
		pluginInterface.UiBuilder.Draw += _windows.Draw;
		pluginInterface.UiBuilder.OpenConfigUi += OpenSettingsTab;
		_commands.AddHandler("/echovault", new CommandInfo(OnCommand)
		{
			HelpMessage = "Open the Echo settings window. \"/echovault link\" mints a site claim code. \"/echovault stats\" shows your private contribution stats."
		});
		_supervisor = new IdentitySupervisor(ReadLocalContentIdOrZero, TryActivate, Deactivate, () => DateTimeOffset.UtcNow);
		_framework.Update += OnSupervisorTick;
		Record("lifecycle", "load", "loaded", "ok", "Echo loaded with transparency IPC available.", new { diagnosticsMode = "restricted" });
		log.Information("Echo loaded.");
	}

	private void OnSupervisorTick(IFramework framework)
	{
		if (_disposed)
		{
			return;
		}
		_supervisor.Tick();
		Session.NoteTerritory((ushort)_clientState.TerritoryType);
		if (_supervisor.Phase == IdentityPhase.LoggedOut)
		{
			PluginStateSnapshot pluginStateSnapshot = State.Snapshot();
			if (pluginStateSnapshot.Standby)
			{
				State.SetStandby(v: false);
			}
			if (!pluginStateSnapshot.AwaitingLogin)
			{
				State.SetAwaitingLogin(v: true);
			}
		}
		PluginStateSnapshot pluginStateSnapshot2 = State.Snapshot();
		_overlayWindow.IsOpen = pluginStateSnapshot2.OverlayEnabled && !pluginStateSnapshot2.AwaitingLogin && !pluginStateSnapshot2.Standby;
		long sightingsDropped = pluginStateSnapshot2.SightingsDropped;
		if (sightingsDropped > _lastDroppedLogged && DateTimeOffset.UtcNow - _lastDroppedLogAt > TimeSpan.FromMinutes(5L))
		{
			_log.Warning("Echo outbox full: {Dropped} oldest sightings dropped this session.", sightingsDropped);
			_lastDroppedLogged = sightingsDropped;
			_lastDroppedLogAt = DateTimeOffset.UtcNow;
		}
		DateTimeOffset now = DateTimeOffset.UtcNow;
		if (now - _lastTransparencySnapshotAt >= TimeSpan.FromMilliseconds(250.0))
		{
			_lastTransparencySnapshotAt = now;
			UpdateTransparencySnapshot(pluginStateSnapshot2, now);
		}
	}

	private ulong ReadLocalContentIdOrZero()
	{
		IPlayerCharacter localPlayer = _objectTable.LocalPlayer;
		if (localPlayer != null)
		{
			return ReadContentId(localPlayer);
		}
		return 0uL;
	}

	private bool TryActivate(ulong contentId)
	{
		Record("lifecycle", "activate", "attempt", "started", "Echo activation started for the current game identity.", new { contentId });
		InstancePaths instancePaths = new InstancePaths(_configDir, contentId);
		InstanceLock instanceLock = InstanceLock.TryAcquire(instancePaths.LockPath);
		if (instanceLock == null)
		{
			State.SetStandby(v: true);
			State.SetAwaitingLogin(v: false);
			_log.Warning("Echo standby: another process is already running Echo as this character.");
			Record("lifecycle", "activate", "lock", "standby", "Activation entered standby because another process owns the identity lock.", new { contentId });
			return false;
		}
		try
		{
			LegacyIdentityMigrator.TryAdopt(_configDir, instancePaths);
			_instanceLock = instanceLock;
			KeyStore keyStore = new KeyStore(instancePaths.KeysPath, new DpapiKeyProtector());
			_keyStore = keyStore;
			EchoApiClient client = (_client = new EchoApiClient(_http, keyStore, delegate(string msg)
			{
				_log.Information("[Echo] {Message}", msg);
			}, null, _transparency));
			PluginState state = State;
			StoredCredentials storedCredentials = keyStore.Load();
			RegistrationStatus registration;
			if ((object)storedCredentials != null)
			{
				bool flag;
				switch (storedCredentials.Tier)
				{
				case "standard":
				case "trusted":
				case "verified":
					flag = true;
					break;
				default:
					flag = false;
					break;
				}
				registration = ((!flag) ? RegistrationStatus.Registered : RegistrationStatus.Verified);
			}
			else
			{
				registration = RegistrationStatus.Unregistered;
			}
			state.SetRegistration(registration);
			State.SetStandby(v: false);
			State.SetAwaitingLogin(v: false);
			Activate(instancePaths.OutboxPath, client);
			Record("lifecycle", "activate", "complete", "ok", "Echo activated for the current game identity.", new
			{
				contentId,
				registration = registration.ToString().ToLowerInvariant(),
				storedCredentials?.UploaderId,
				storedCredentials?.Tier
			});
			UpdateTransparencySnapshot(State.Snapshot(), DateTimeOffset.UtcNow);
			_log.Information("Echo active for this character's identity.");
			return true;
		}
		catch (Exception exception)
		{
			_sweeper?.Dispose();
			_sweeper = null;
			_social?.Dispose();
			_social = null;
			_nameCache?.Dispose();
			_nameCache = null;
			_searchSweeper?.Dispose();
			_searchSweeper = null;
			Outbox = null;
			_client = null;
			_keyStore = null;
			_backoff = null;
			_sessionCts?.Cancel();
			_sessionCts?.Dispose();
			_sessionCts = null;
			_instanceLock = null;
			instanceLock.Dispose();
			_log.Error(exception, "Echo activation failed; retrying on the normal interval.");
			Record("lifecycle", "activate", "complete", "error", "Echo activation failed.", new
			{
				contentId,
				exceptionType = exception.GetType().FullName,
				exception.Message
			});
			return false;
		}
	}

	private void Activate(string outboxPath, EchoApiClient client)
	{
		State.ResetSessionUploaded();
		Session.Start();
		Health.Reset();
		CancellationTokenSource sessionCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
		_sessionCts = sessionCts;
		Engine = new CaptureEngine(null, _transparency);
		SocialEngine = new CaptureEngine(TimeSpan.FromMinutes(15L), _transparency);
		SearchEngine = new CaptureEngine(null, _transparency);
		NameCacheEngine = new CaptureEngine(null, _transparency);
		Outbox outbox = (Outbox = new Outbox(outboxPath, 52428800L, _transparency));
		BackoffPolicy backoff = new BackoffPolicy();
		_backoff = backoff;
		DrainLoop drain = new DrainLoop(outbox, client, backoff, State, null, Health, Session, _transparency);
		_sweeper = new ObjectTableSweeper(_framework, _objectTable, _clientState, Engine, outbox, State, _log, _transparency);
		_sweeper.Enable();
		_social = new SocialCollector(_framework, _partyList, _objectTable, _dataManager, SocialEngine, SearchEngine, outbox, State, _log, _transparency);
		_social.Enable();
		_nameCache = new NameCacheCollector(_framework, _partyFinderGui, _contextMenu, _objectTable, NameCacheEngine, outbox, State, _log, _transparency);
		_nameCache.Enable();
		_searchSweeper = new SearchSweeper(_framework, _objectTable, _condition, State, _log, _transparency);
		_searchSweeper.Enable();
		drain.OnConfig = delegate(ConfigResponse config)
		{
			TimeSpan cadence = TimeSpan.FromSeconds(config.CaptureCadenceSeconds);
			TimeSpan floor = TimeSpan.FromSeconds(config.MinEmitIntervalSeconds);
			Engine.SetCadence(cadence);
			Engine.SetFloor(floor);
			SocialEngine.SetCadence(TimeSpan.FromSeconds(config.SocialCadenceSeconds));
			SocialEngine.SetFloor(floor);
			SearchEngine.SetCadence(cadence);
			SearchEngine.SetFloor(floor);
			NameCacheEngine.SetCadence(cadence);
			NameCacheEngine.SetFloor(floor);
		};
		_drainTask = Task.Run(async delegate
		{
			await drain.RunAsync("0.8.1", sessionCts.Token);
		}, sessionCts.Token);
	}

	private void Deactivate()
	{
		Record("lifecycle", "deactivate", "started", "ok", "Echo deactivation started.", new { phase = _supervisor.Phase.ToString() });
		_sweeper?.Dispose();
		_sweeper = null;
		_social?.Dispose();
		_social = null;
		_nameCache?.Dispose();
		_nameCache = null;
		_searchSweeper?.Dispose();
		_searchSweeper = null;
		Outbox = null;
		_client = null;
		_keyStore = null;
		_backoff = null;
		State.SetAwaitingLogin(v: true);
		State.SetStandby(v: false);
		State.SetRegistration(RegistrationStatus.Unregistered);
		State.SetOutboxDepth(0);
		State.SetError(null);
		State.SetServerBusy(v: false);
		State.ResetSessionUploaded();
		Session.Stop();
		UpdateTransparencySnapshot(State.Snapshot(), DateTimeOffset.UtcNow);
		CancellationTokenSource cts = _sessionCts;
		Task drain = _drainTask;
		InstanceLock handle = _instanceLock;
		_sessionCts = null;
		_drainTask = null;
		_instanceLock = null;
		cts?.Cancel();
		Task.Run(async delegate
		{
			try
			{
				if (drain != null)
				{
					await drain;
				}
			}
			catch (Exception)
			{
			}
			finally
			{
				handle?.Dispose();
				cts?.Dispose();
			}
		});
	}

	private void ToggleWindow()
	{
		_mainWindow.IsOpen = !_mainWindow.IsOpen;
	}

	private void OpenSettingsTab()
	{
		_mainWindow.OpenTab(MainTab.Settings);
	}

	private void SaveSettings()
	{
		PluginStateSnapshot pluginStateSnapshot = State.Snapshot();
		PersistedSettings next = new PersistedSettings(pluginStateSnapshot.CaptureEnabled, pluginStateSnapshot.SocialCaptureEnabled, pluginStateSnapshot.NameCacheCaptureEnabled, pluginStateSnapshot.SearchCaptureEnabled, pluginStateSnapshot.ContextMenuLinkEnabled, pluginStateSnapshot.AutoSearchEnabled, pluginStateSnapshot.OverlayEnabled, pluginStateSnapshot.OverlayClickThrough, pluginStateSnapshot.OverlayLocked);
		_settingsStore.Save(next);
		RecordSettingChanges(_lastSavedSettings, next);
		_lastSavedSettings = next;
	}

	private void RecordSettingChanges(PersistedSettings before, PersistedSettings after)
	{
		RecordSettingChange("captureEnabled", before.CaptureEnabled, after.CaptureEnabled);
		RecordSettingChange("socialCaptureEnabled", before.SocialCaptureEnabled, after.SocialCaptureEnabled);
		RecordSettingChange("nameCacheCaptureEnabled", before.NameCacheCaptureEnabled, after.NameCacheCaptureEnabled);
		RecordSettingChange("searchCaptureEnabled", before.SearchCaptureEnabled, after.SearchCaptureEnabled);
		RecordSettingChange("contextMenuLinkEnabled", before.ContextMenuLinkEnabled, after.ContextMenuLinkEnabled);
		RecordSettingChange("autoSearchEnabled", before.AutoSearchEnabled, after.AutoSearchEnabled);
		RecordSettingChange("overlayEnabled", before.OverlayEnabled, after.OverlayEnabled);
		RecordSettingChange("overlayClickThrough", before.OverlayClickThrough, after.OverlayClickThrough);
		RecordSettingChange("overlayLocked", before.OverlayLocked, after.OverlayLocked);
	}

	private void RecordSettingChange(string name, bool before, bool after)
	{
		if (before != after)
		{
			Record("settings", name, "saved", "changed", $"Setting {name} changed.", new { before, after });
		}
	}

	private void UpdateTransparencySnapshot(PluginStateSnapshot state, DateTimeOffset now)
	{
		StoredCredentials? credentials = _keyStore?.Load();
		Outbox? outbox = Outbox;
		TransparencyBackoffSnapshot backoff = _backoff?.Snapshot(now) ?? new TransparencyBackoffSnapshot(true, null, 0, 0);
		string phase = state.AwaitingLogin ? "logged-out" : state.Standby ? "standby" : _supervisor.Phase.ToString().ToLowerInvariant();
		_transparencySnapshot.Update(new TransparencySnapshot(
			TransparencyJournal.SchemaVersion,
			PluginVersion,
			phase,
			new TransparencyCaptureSnapshot(
				state.CaptureEnabled,
				state.SocialCaptureEnabled,
				state.NameCacheCaptureEnabled,
				state.SearchCaptureEnabled,
				state.AutoSearchEnabled),
			new TransparencyIdentitySnapshot(
				state.Registration.ToString().ToLowerInvariant(),
				credentials?.Tier,
				credentials?.UploaderId,
				TransparencyRedactor.DescribeCredential(credentials?.ApiKey),
				TransparencyRedactor.DescribeCredential(credentials?.HmacSecretBase64),
				TransparencyRedactor.DescribeCredential(credentials?.SessionToken),
				credentials?.SessionExpiresAt),
			Session.Snapshot(),
			TransparencySnapshot.FromReporter(state.Reporter),
			(ushort)_clientState.TerritoryType,
			new TransparencyOutboxSnapshot(
				outbox?.Count() ?? 0,
				outbox?.SizeBytes() ?? 0,
				outbox?.MaxBytes ?? 0,
				outbox?.EvictedTotal ?? 0),
			new TransparencyUploadSnapshot(
				state.LastUploadAt,
				state.ServerAllowsIngest,
				state.ServerBusy,
				state.LastError,
				backoff),
			_transparency.SnapshotStats()));
	}

	private void Record(string category, string operation, string phase, string outcome, string summary, object details)
	{
		_transparency.Record(new TransparencyEventDraft(
			category,
			operation,
			phase,
			outcome,
			null,
			summary,
			TransparencyJson.ToElement(details)));
	}

	private void OnCommand(string command, string args)
	{
		string trimmed = args.Trim();
		string action = string.Equals(trimmed, "link", StringComparison.OrdinalIgnoreCase)
			? "link"
			: string.Equals(trimmed, "stats", StringComparison.OrdinalIgnoreCase)
				? "stats"
				: trimmed.StartsWith("appeal", StringComparison.OrdinalIgnoreCase) ? "appeal" : "toggle-window";
		Record("ui", "command", "local", "received", "Echo command received.", new { command, action });
		if (string.Equals(trimmed, "link", StringComparison.OrdinalIgnoreCase))
		{
			_ = LinkAsync();
		}
		else if (string.Equals(trimmed, "stats", StringComparison.OrdinalIgnoreCase))
		{
			_ = StatsAsync();
		}
		else if (args.StartsWith("appeal", StringComparison.OrdinalIgnoreCase))
		{
			string text = ((args.Length > 6) ? args.Substring(6).Trim() : null);
			_ = AppealAsync(string.IsNullOrWhiteSpace(text) ? null : text);
		}
		else
		{
			ToggleWindow();
		}
	}

	private unsafe static ulong ReadContentId(IPlayerCharacter local)
	{
		return ((BattleChara*)local.Address)->ContentId;
	}

	private async Task LinkAsync()
	{
		try
		{
			IPlayerCharacter localPlayer = _objectTable.LocalPlayer;
			if (localPlayer == null)
			{
				_chat.Print("Echo: log in to a character first.");
				return;
			}
			ulong num = ReadContentId(localPlayer);
			string textValue = localPlayer.Name.TextValue;
			uint rowId = localPlayer.HomeWorld.RowId;
			if (num == 0L)
			{
				_chat.Print("Echo: could not read the character id - try again in a moment.");
				return;
			}
			EchoApiClient client = _client;
			if (client == null)
			{
				_chat.Print("Echo: not active in this window yet - try again in a moment.");
				return;
			}
			LinkStartResult linkStartResult = await client.LinkStartAsync(new LinkStartRequest(2, num, textValue, rowId), _cts.Token);
			IChatGui chat = _chat;
			LinkStartResponse response = linkStartResult.Response;
			chat.Print(((object)response != null) ? ("Echo: claim code " + response.Code + " - enter it at echovault.gg/me within 10 minutes. The /echovault window shows it with a copy button.") : ("Echo: " + LinkClaimMessages.Describe(linkStartResult.Error)));
		}
		catch (Exception)
		{
			try
			{
				_chat.Print("Echo: link failed - unexpected error.");
			}
			catch
			{
			}
		}
	}

	private async Task AppealAsync(string? note)
	{
		try
		{
			EchoApiClient client = _client;
			if (client == null)
			{
				_chat.Print("Echo: log in to a character first.");
				return;
			}
			bool flag = await client.AppealAsync(note, _cts.Token);
			_chat.Print(flag ? "Echo: appeal submitted. It will be reviewed by the operator." : "Echo: could not reach the server. Try again later.");
		}
		catch (Exception)
		{
			try
			{
				_chat.Print("Echo: could not reach the server. Try again later.");
			}
			catch
			{
			}
		}
	}

	private async Task StatsAsync()
	{
		try
		{
			PluginStateSnapshot snap = State.Snapshot();
			EchoApiClient client = _client;
			if (client == null)
			{
				_chat.Print("Echo: log in to a character first.");
				return;
			}
			ScannerStatsResponse scannerStatsResponse = await client.GetScannerStatsAsync(_cts.Token);
			if ((object)scannerStatsResponse == null)
			{
				_chat.Print("Echo: could not reach the server. Try again later.");
				return;
			}
			IChatGui chat = _chat;
			string obj = $"Echo: lifetime {scannerStatsResponse.LifetimeSightings:N0} sightings, {scannerStatsResponse.WeekSightings:N0} this week";
			ScannerBestWeek bestWeek = scannerStatsResponse.BestWeek;
			chat.Print(obj + (((object)bestWeek != null) ? $" (best week {bestWeek.Count:N0})" : "") + ".");
			_chat.Print($"Echo: {scannerStatsResponse.CharactersObserved:N0} characters observed, {scannerStatsResponse.CharactersContributed:N0} first added by you, {scannerStatsResponse.TerritoriesCovered:N0} territories covered.");
			int? percentileBand = scannerStatsResponse.PercentileBand;
			if (percentileBand.HasValue)
			{
				int valueOrDefault = percentileBand.GetValueOrDefault();
				if (valueOrDefault <= 75)
				{
					_chat.Print($"Echo: you're in the top {valueOrDefault}% of contributors this week.");
				}
			}
			if (!snap.Standby)
			{
				_chat.Print($"Echo: this session: {snap.SessionSightingsUploaded:N0} sightings uploaded.");
			}
		}
		catch (Exception)
		{
			try
			{
				_chat.Print("Echo: could not reach the server. Try again later.");
			}
			catch
			{
			}
		}
	}

	public void Dispose()
	{
		Record("lifecycle", "dispose", "started", "ok", "Echo plugin disposal started.", new { pluginVersion = PluginVersion });
		_disposed = true;
		_framework.Update -= OnSupervisorTick;
		_commands.RemoveHandler("/echovault");
		_pluginInterface.UiBuilder.Draw -= _windows.Draw;
		_pluginInterface.UiBuilder.OpenConfigUi -= OpenSettingsTab;
		Record("ipc", "unregister", "dispose", "started", "Transparency IPC channels are being unregistered.", new
		{
			channels = TransparencyCapabilities.Create().Endpoints
		});
		_transparencyIpc.Dispose();
		_windows.RemoveAllWindows();
		_sweeper?.Dispose();
		_social?.Dispose();
		_nameCache?.Dispose();
		_searchSweeper?.Dispose();
		_cts.Cancel();
		try
		{
			_drainTask?.Wait(TimeSpan.FromSeconds(5L));
		}
		catch (AggregateException)
		{
		}
		_http.Dispose();
		_cts.Dispose();
		_sessionCts?.Dispose();
		_instanceLock?.Dispose();
	}
}
