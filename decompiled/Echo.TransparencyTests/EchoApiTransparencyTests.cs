using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Echo.Core;
using Echo.Wire;

namespace Echo.TransparencyTests;

public sealed class EchoApiTransparencyTests
{
    [Fact]
    public async Task Signed_ingest_records_the_dispatched_canonical_request_and_exact_payload_without_secrets()
    {
        using var directory = new TemporaryDirectory();
        var keys = CreateKeys(directory);
        keys.Save(Credentials());
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK, "{\"accepted\":1}"));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test") };
        var journal = new TransparencyJournal();
        var signingObservedBeforeDispatch = false;
        journal.Recorded += value =>
        {
            if (value.Category == "signing")
            {
                signingObservedBeforeDispatch = !handler.Dispatched;
            }
        };
        var client = new EchoApiClient(http, keys, transparency: journal);
        var batch = Batch();

        var result = await client.IngestAsync(batch, CancellationToken.None);

        Assert.True(result.Success);
        Assert.False(signingObservedBeforeDispatch);
        Assert.Equal("/v1/ingest", handler.Request?.RequestUri?.AbsolutePath);
        var actualBody = await handler.Request!.Content!.ReadAsStringAsync();
        Assert.Equal(JsonSerializer.Serialize(batch, WireJson.Options), actualBody);

        var events = journal.GetEvents(0, 50).Events;
        var signing = Assert.Single(events, value => value.Category == "signing");
        var request = Assert.Single(events, value => value.Category == "http" && value.Phase == "response");
        var canonical = signing.Details.GetProperty("canonicalRequest").GetString()!;
        var signature = signing.Details.GetProperty("signature").GetString()!;
        Assert.Equal(handler.Request.Headers.GetValues("X-Echo-Signature").Single(), signature);
        Assert.Equal(HmacSigner.Sign(Convert.FromBase64String(Credentials().HmacSecretBase64), canonical), signature);
        Assert.Equal(actualBody, request.Details.GetProperty("requestBodyRaw").GetString());
        Assert.Equal(200, request.Details.GetProperty("statusCode").GetInt32());

        var allJson = string.Join('\n', events.Select(TransparencyJson.Serialize));
        Assert.DoesNotContain("api-secret", allJson, StringComparison.Ordinal);
        Assert.DoesNotContain("hmac-secret", allJson, StringComparison.Ordinal);
        Assert.DoesNotContain("session-secret", allJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Registration_and_session_responses_are_recursively_redacted_but_identity_is_visible()
    {
        using var directory = new TemporaryDirectory();
        var hmacBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("hmac-secret"));
        var handler = new RecordingHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/v1/auth/register" => Json(HttpStatusCode.OK,
                $"{{\"uploaderId\":\"uploader-1\",\"apiKey\":\"api-secret\",\"hmacSecret\":\"{hmacBase64}\"}}"),
            "/v1/auth/session" => Json(HttpStatusCode.OK,
                "{\"token\":\"session-secret\",\"expiresAt\":\"2026-08-01T00:00:00Z\",\"tier\":\"unverified\"}"),
            _ => throw new InvalidOperationException(request.RequestUri.AbsolutePath),
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test") };
        var journal = new TransparencyJournal();
        var client = new EchoApiClient(http, CreateKeys(directory), transparency: journal);

        Assert.True(await client.EnsureRegisteredAsync("0.8.1", CancellationToken.None));
        Assert.True(await client.EnsureSessionAsync(CancellationToken.None));

        var events = journal.GetEvents(0, 100).Events;
        var allJson = string.Join('\n', events.Select(TransparencyJson.Serialize));
        Assert.Contains("uploader-1", allJson, StringComparison.Ordinal);
        Assert.Contains("unverified", allJson, StringComparison.Ordinal);
        Assert.DoesNotContain("api-secret", allJson, StringComparison.Ordinal);
        Assert.DoesNotContain(hmacBase64, allJson, StringComparison.Ordinal);
        Assert.DoesNotContain("session-secret", allJson, StringComparison.Ordinal);
        Assert.Contains(events, value => value.Category == "authentication" && value.Operation == "registration");
        Assert.Contains(events, value => value.Category == "authentication" && value.Operation == "session");
    }

    [Fact]
    public async Task Claim_codes_are_not_exposed_by_http_observation()
    {
        using var directory = new TemporaryDirectory();
        var keys = CreateKeys(directory);
        keys.Save(Credentials());
        var handler = new RecordingHandler(_ => Json(HttpStatusCode.OK,
            "{\"code\":\"CLAIM-SECRET\",\"expiresAt\":\"2026-08-01T00:00:00Z\"}"));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://example.test") };
        var journal = new TransparencyJournal();
        var client = new EchoApiClient(http, keys, transparency: journal);

        var result = await client.LinkStartAsync(
            new LinkStartRequest(2, 1234, "Alice Example", 21),
            CancellationToken.None);

        Assert.NotNull(result.Response);
        var events = journal.GetEvents(0, 100).Events;
        var allJson = string.Join('\n', events.Select(TransparencyJson.Serialize));
        Assert.DoesNotContain("CLAIM-SECRET", allJson, StringComparison.Ordinal);
        var response = Assert.Single(events, value => value.Category == "http" && value.Phase == "response");
        var code = response.Details.GetProperty("responseBody").GetProperty("code");
        Assert.True(code.GetProperty("redacted").GetBoolean());
        Assert.False(code.TryGetProperty("fingerprintSha256", out _));
    }

    private static StoredCredentials Credentials() => new(
        "uploader-1",
        "api-secret",
        Convert.ToBase64String(Encoding.UTF8.GetBytes("hmac-secret")),
        "session-secret",
        DateTimeOffset.UtcNow.AddHours(2),
        "unverified");

    private static IngestBatch Batch() => new(
        2,
        "0.8.1",
        new ReporterSelf(777, 1, 2, 3),
        new List<Sighting>
        {
            new(18_014_398_509_481_985UL, "Alice Example", 21, 21, 777, 4, 5, 6, 19, 90, null, null,
                DateTimeOffset.Parse("2026-07-29T12:00:00Z"), "object-table"),
        },
        false);

    private static KeyStore CreateKeys(TemporaryDirectory directory) =>
        new(directory.File("keys.json"), new PlaintextKeyProtector());

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public bool Dispatched { get; private set; }
        public HttpRequestMessage? Request { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Dispatched = true;
            Request = request;
            return Task.FromResult(respond(request));
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"echo-api-{Guid.NewGuid():N}");

        public TemporaryDirectory() => Directory.CreateDirectory(_path);
        public string File(string name) => Path.Combine(_path, name);
        public void Dispose() => Directory.Delete(_path, recursive: true);
    }
}
