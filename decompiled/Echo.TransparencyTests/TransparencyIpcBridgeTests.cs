using System.Text.Json;
using Echo.Core;

namespace Echo.TransparencyTests;

public sealed class TransparencyIpcBridgeTests
{
    [Fact]
    public void Bridge_registers_the_five_channels_and_returns_schema_one_json()
    {
        var gates = new FakeCallGates();
        var journal = new TransparencyJournal();
        var cache = new TransparencySnapshotCache("0.8.1");
        var exposure = new TransparencyExposureState();
        var projector = new TransparencyProjector(exposure);
        var openCount = 0;
        using var bridge = new TransparencyIpcBridge(gates, journal, cache, projector, () => openCount++, _ => { });

        Assert.Equal(new[]
        {
            "Echo.Transparency.v1.GetCapabilities",
            "Echo.Transparency.v1.GetEvents",
            "Echo.Transparency.v1.GetSnapshot",
        }, gates.FunctionNames.Order());
        Assert.Equal(new[] { "Echo.Transparency.v1.OpenUi" }, gates.ActionNames);
        Assert.Equal(new[] { "Echo.Transparency.v1.Event" }, gates.EventNames);
        Assert.Contains("\"schemaVersion\":1", gates.Call("Echo.Transparency.v1.GetCapabilities"), StringComparison.Ordinal);
        Assert.Contains("\"schemaVersion\":1", gates.Call("Echo.Transparency.v1.GetSnapshot"), StringComparison.Ordinal);

        gates.Invoke(TransparencyIpcBridge.OpenUiChannel);
        Assert.Equal(TransparencyDiagnosticsMode.Restricted, exposure.Mode);
        Assert.Equal(1, openCount);
    }

    [Fact]
    public void Bridge_projects_capabilities_snapshot_pages_and_live_events_using_the_shared_current_mode()
    {
        var gates = new FakeCallGates();
        var journal = new TransparencyJournal();
        var cache = new TransparencySnapshotCache("0.8.1");
        cache.Update(TransparencySnapshot.Empty("0.8.1") with
        {
            Identity = new TransparencyIdentitySnapshot(
                "registered",
                "trusted",
                "uploader-123",
                new CredentialDescriptor(true, "api-fingerprint"),
                new CredentialDescriptor(true, "hmac-fingerprint"),
                new CredentialDescriptor(true, "session-fingerprint"),
                null),
        });
        var exposure = new TransparencyExposureState();
        var projector = new TransparencyProjector(exposure);
        using var bridge = new TransparencyIpcBridge(
            gates,
            journal,
            cache,
            projector,
            () => { },
            _ => { });

        journal.Record(DetailedDraft());

        using var restrictedCapabilities = JsonDocument.Parse(gates.Call(TransparencyIpcBridge.GetCapabilitiesChannel));
        using var restrictedSnapshot = JsonDocument.Parse(gates.Call(TransparencyIpcBridge.GetSnapshotChannel));
        using var restrictedPage = JsonDocument.Parse(gates.CallPage(TransparencyIpcBridge.GetEventsChannel, 0, 20));
        using var restrictedLive = JsonDocument.Parse(Assert.Single(gates.Messages));
        Assert.Equal("restricted", restrictedCapabilities.RootElement.GetProperty("diagnosticsMode").GetString());
        Assert.Equal(JsonValueKind.Null, restrictedSnapshot.RootElement.GetProperty("identity").GetProperty("uploaderId").ValueKind);
        Assert.Equal("restricted", restrictedSnapshot.RootElement.GetProperty("diagnosticsMode").GetString());
        AssertRestrictedDetails(restrictedPage.RootElement.GetProperty("events")[0].GetProperty("details"));
        AssertRestrictedDetails(restrictedLive.RootElement.GetProperty("details"));

        exposure.RequestEnable();
        exposure.ConfirmEnable();

        using var expandedCapabilities = JsonDocument.Parse(gates.Call(TransparencyIpcBridge.GetCapabilitiesChannel));
        using var expandedSnapshot = JsonDocument.Parse(gates.Call(TransparencyIpcBridge.GetSnapshotChannel));
        using var expandedPage = JsonDocument.Parse(gates.CallPage(TransparencyIpcBridge.GetEventsChannel, 0, 20));
        Assert.Equal("expanded", expandedCapabilities.RootElement.GetProperty("diagnosticsMode").GetString());
        Assert.Equal("uploader-123", expandedSnapshot.RootElement.GetProperty("identity").GetProperty("uploaderId").GetString());
        Assert.Equal("expanded", expandedSnapshot.RootElement.GetProperty("diagnosticsMode").GetString());
        AssertExpandedDetails(expandedPage.RootElement.GetProperty("events")[0].GetProperty("details"));

        journal.Record(DetailedDraft());

        using var expandedLive = JsonDocument.Parse(gates.Messages[^1]);
        AssertExpandedDetails(expandedLive.RootElement.GetProperty("details"));
    }

    [Fact]
    public void Function_projection_failure_returns_safe_schema_error_and_reports_the_exception()
    {
        var gates = new FakeCallGates();
        var journal = new TransparencyJournal();
        var cache = new TransparencySnapshotCache("0.8.1");
        cache.Update(TransparencySnapshot.Empty("0.8.1") with { Identity = null! });
        var failures = new List<Exception>();
        using var bridge = new TransparencyIpcBridge(
            gates,
            journal,
            cache,
            new TransparencyProjector(new TransparencyExposureState()),
            () => { },
            failures.Add);

        var payload = gates.Call(TransparencyIpcBridge.GetSnapshotChannel);

        using var document = JsonDocument.Parse(payload);
        Assert.Equal(1, document.RootElement.GetProperty("schemaVersion").GetInt32());
        var error = document.RootElement.GetProperty("error");
        Assert.Equal("projection_failed", error.GetProperty("code").GetString());
        Assert.Equal("Transparency data could not be safely projected.", error.GetProperty("message").GetString());
        Assert.Single(failures);
        Assert.DoesNotContain(failures[0].Message, payload, StringComparison.Ordinal);
    }

    [Fact]
    public void Event_page_clamps_limit_and_rejects_negative_cursor()
    {
        var gates = new FakeCallGates();
        var journal = new TransparencyJournal();
        using var bridge = new TransparencyIpcBridge(
            gates,
            journal,
            new TransparencySnapshotCache("0.8.1"),
            new TransparencyProjector(new TransparencyExposureState()),
            () => { },
            _ => { });
        journal.Record(Draft());

        using var clamped = JsonDocument.Parse(gates.CallPage("Echo.Transparency.v1.GetEvents", 0, 999));
        using var invalid = JsonDocument.Parse(gates.CallPage("Echo.Transparency.v1.GetEvents", -1, 20));

        Assert.Equal(500, clamped.RootElement.GetProperty("limit").GetInt32());
        Assert.Equal(1, clamped.RootElement.GetProperty("events").GetArrayLength());
        Assert.Equal("invalid_after_sequence", invalid.RootElement.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public void Recorded_events_publish_once_and_disposal_stops_publication_before_unregistration()
    {
        var gates = new FakeCallGates();
        var journal = new TransparencyJournal();
        var bridge = new TransparencyIpcBridge(
            gates,
            journal,
            new TransparencySnapshotCache("0.8.1"),
            new TransparencyProjector(new TransparencyExposureState()),
            () => { },
            _ => { });

        journal.Record(Draft());
        bridge.Dispose();
        journal.Record(Draft());

        Assert.Single(gates.Messages);
        Assert.Contains("\"sequence\":1", gates.Messages[0], StringComparison.Ordinal);
        Assert.Equal(new[]
        {
            "Echo.Transparency.v1.GetCapabilities",
            "Echo.Transparency.v1.GetEvents",
            "Echo.Transparency.v1.GetSnapshot",
        }, gates.UnregisteredFunctions.Order());
        Assert.Equal(new[] { "Echo.Transparency.v1.OpenUi" }, gates.UnregisteredActions);
        Assert.True(gates.StoppedBeforeUnregister);
    }

    [Fact]
    public void Event_delivery_failure_is_recorded_and_never_escapes_the_journal()
    {
        var gates = new FakeCallGates { ThrowOnSend = true };
        var journal = new TransparencyJournal();
        var failures = new List<Exception>();
        using var bridge = new TransparencyIpcBridge(
            gates,
            journal,
            new TransparencySnapshotCache("0.8.1"),
            new TransparencyProjector(new TransparencyExposureState()),
            () => { },
            failures.Add);

        var exception = Xunit.Record.Exception(() => journal.Record(Draft()));

        Assert.Null(exception);
        Assert.NotEmpty(failures);
        Assert.Contains(journal.GetEvents(0, 20).Events,
            value => value.Category == "ipc" && value.Operation == "delivery" && value.Outcome == "error");
    }

    private static TransparencyEventDraft Draft() => new(
        "capture", "candidate", "active", "observed", "object-table", "candidate",
        JsonSerializer.SerializeToElement(new { value = 1 }));

    private static TransparencyEventDraft DetailedDraft() => new(
        "capture",
        "candidate",
        "active",
        "observed",
        "object-table",
        "candidate",
        TransparencyJson.ToElement(new
        {
            name = "Alice Example",
            contentId = 1234UL,
            apiKey = "IPC-API-SECRET",
            path = "/v1/ingest",
        }));

    private static void AssertRestrictedDetails(JsonElement details)
    {
        Assert.True(details.GetProperty("name").GetProperty("restricted").GetBoolean());
        Assert.True(details.GetProperty("contentId").GetProperty("restricted").GetBoolean());
        Assert.Equal("/v1/ingest", details.GetProperty("path").GetString());
        Assert.DoesNotContain("IPC-API-SECRET", details.GetRawText(), StringComparison.Ordinal);
    }

    private static void AssertExpandedDetails(JsonElement details)
    {
        Assert.Equal("Alice Example", details.GetProperty("name").GetString());
        Assert.Equal(1234UL, details.GetProperty("contentId").GetUInt64());
        Assert.Equal("/v1/ingest", details.GetProperty("path").GetString());
        Assert.DoesNotContain("IPC-API-SECRET", details.GetRawText(), StringComparison.Ordinal);
    }

    private sealed class FakeCallGates : ITransparencyCallGates
    {
        private readonly Dictionary<string, Func<string>> _functions = new();
        private readonly Dictionary<string, Func<long, int, string>> _pagedFunctions = new();
        private readonly Dictionary<string, Action> _actions = new();
        private bool _eventEnabled;

        public bool ThrowOnSend { get; init; }
        public List<string> EventNames { get; } = new();
        public List<string> Messages { get; } = new();
        public List<string> UnregisteredFunctions { get; } = new();
        public List<string> UnregisteredActions { get; } = new();
        public bool StoppedBeforeUnregister { get; private set; }
        public IReadOnlyCollection<string> FunctionNames => _functions.Keys.Concat(_pagedFunctions.Keys).ToArray();
        public IReadOnlyCollection<string> ActionNames => _actions.Keys.ToArray();

        public void RegisterFunction(string name, Func<string> callback) => _functions.Add(name, callback);
        public void RegisterPagedFunction(string name, Func<long, int, string> callback) => _pagedFunctions.Add(name, callback);
        public void RegisterAction(string name, Action callback) => _actions.Add(name, callback);
        public void RegisterEvent(string name)
        {
            EventNames.Add(name);
            _eventEnabled = true;
        }

        public void SendEvent(string name, string payload)
        {
            if (ThrowOnSend)
            {
                throw new InvalidOperationException("IPC subscriber failed");
            }
            if (_eventEnabled)
            {
                Messages.Add(payload);
            }
        }

        public void StopEvent(string name) => _eventEnabled = false;
        public void UnregisterFunction(string name)
        {
            StoppedBeforeUnregister = !_eventEnabled;
            UnregisteredFunctions.Add(name);
        }
        public void UnregisterAction(string name)
        {
            StoppedBeforeUnregister = !_eventEnabled;
            UnregisteredActions.Add(name);
        }

        public string Call(string name) => _functions[name]();
        public string CallPage(string name, long after, int limit) => _pagedFunctions[name](after, limit);
        public void Invoke(string name) => _actions[name]();
    }
}
