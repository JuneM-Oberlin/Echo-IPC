using System.Net;
using System.Text;
using System.Text.Json;
using Echo.Core;
using Echo.Wire;

namespace Echo.TransparencyTests;

public sealed class DrainLoopTransparencyTests
{
    [Fact]
    public async Task Successful_drain_records_malformed_line_exact_batch_and_commit()
    {
        using var directory = new TemporaryDirectory();
        var journal = new TransparencyJournal();
        var outbox = new Outbox(directory.File("outbox.jsonl"), transparency: journal);
        var sighting = Sighting();
        outbox.Append(JsonSerializer.Serialize(sighting, WireJson.Options));
        outbox.Append("{malformed");
        var state = new PluginState();
        state.SetReporter(new ReporterSelf(777, 1, 2, 3));
        var backoff = new BackoffPolicy();
        using var http = Client(directory, HttpStatusCode.OK, journal);
        var drain = new DrainLoop(outbox, http.Client, backoff, state, transparency: journal)
        {
            IdleDelay = TimeSpan.FromMilliseconds(1),
            ConfigRefreshInterval = TimeSpan.FromHours(1),
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        var run = drain.RunAsync("0.8.1", cts.Token);
        await WaitUntil(() => state.Snapshot().LastUploadAt != null, cts.Token);
        cts.Cancel();
        await run;

        Assert.Equal(0, outbox.Count());
        var events = journal.GetEvents(0, 200).Events;
        Assert.Contains(events, value => value.Operation == "parse-line" && value.Outcome == "malformed");
        var batchEvent = Assert.Single(events, value => value.Category == "batch" && value.Phase == "constructed");
        var batch = batchEvent.Details.GetProperty("batch").Deserialize<IngestBatch>(WireJson.Options);
        Assert.Equal(sighting, Assert.Single(batch!.Sightings));
        Assert.Equal(1, batch.Reporter.X);
        Assert.Contains(events, value => value.Category == "batch" && value.Outcome == "accepted");
    }

    [Fact]
    public async Task Rate_limit_records_busy_backoff_without_committing_outbox()
    {
        using var directory = new TemporaryDirectory();
        var journal = new TransparencyJournal();
        var outbox = new Outbox(directory.File("outbox.jsonl"), transparency: journal);
        outbox.Append(JsonSerializer.Serialize(Sighting(), WireJson.Options));
        var state = new PluginState();
        var backoff = new BackoffPolicy();
        using var http = Client(directory, HttpStatusCode.TooManyRequests, journal);
        var drain = new DrainLoop(outbox, http.Client, backoff, state, transparency: journal)
        {
            IdleDelay = TimeSpan.FromMilliseconds(1),
            ConfigRefreshInterval = TimeSpan.FromHours(1),
        };
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));

        var run = drain.RunAsync("0.8.1", cts.Token);
        await WaitUntil(() => state.Snapshot().ServerBusy, cts.Token);
        cts.Cancel();
        await run;

        Assert.Equal(1, outbox.Count());
        var snapshot = backoff.Snapshot(DateTimeOffset.UtcNow);
        Assert.Equal(1, snapshot.BusyResponses);
        Assert.NotNull(snapshot.NextAttemptAt);
        Assert.Contains(journal.GetEvents(0, 200).Events,
            value => value.Category == "batch" && value.Outcome == "rate_limited");
    }

    private static async Task WaitUntil(Func<bool> predicate, CancellationToken ct)
    {
        while (!predicate())
        {
            await Task.Delay(10, ct);
        }
    }

    private static Sighting Sighting() => new(
        18_014_398_509_481_985UL,
        "Alice Example",
        21,
        21,
        777,
        4,
        5,
        6,
        19,
        90,
        null,
        null,
        DateTimeOffset.Parse("2026-07-29T12:00:00Z"),
        "object-table");

    private static ClientFixture Client(TemporaryDirectory directory, HttpStatusCode ingestStatus, ITransparencySink sink)
    {
        var keys = new KeyStore(directory.File("keys.json"), new PlaintextKeyProtector());
        keys.Save(new StoredCredentials(
            "uploader-1",
            "api-secret",
            Convert.ToBase64String(Encoding.UTF8.GetBytes("hmac-secret")),
            "session-secret",
            DateTimeOffset.UtcNow.AddHours(2),
            "unverified"));
        var handler = new RoutingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/v1/config" => Json(HttpStatusCode.OK,
                "{\"minPluginVersion\":\"0.8.1\",\"captureCadenceSeconds\":30,\"ingestEnabled\":true,\"minEmitIntervalSeconds\":10,\"socialCadenceSeconds\":900}"),
            "/v1/ingest" => Json(ingestStatus, ingestStatus == HttpStatusCode.OK ? "{\"accepted\":1}" : "{\"error\":\"rate_limited\"}"),
            _ => throw new InvalidOperationException(request.RequestUri.AbsolutePath),
        });
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test") };
        return new ClientFixture(http, new EchoApiClient(http, keys, transparency: sink));
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class RoutingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed record ClientFixture(HttpClient Http, EchoApiClient Client) : IDisposable
    {
        public void Dispose() => Http.Dispose();
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"echo-drain-{Guid.NewGuid():N}");

        public TemporaryDirectory() => Directory.CreateDirectory(_path);
        public string File(string name) => Path.Combine(_path, name);
        public void Dispose() => Directory.Delete(_path, recursive: true);
    }
}
