using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Echo.Wire;

namespace Echo.Core;

public sealed class EchoApiClient(HttpClient http, KeyStore keys, Action<string>? notice = null, Func<DateTimeOffset>? clock = null, ITransparencySink? transparency = null)
{
	private static readonly TimeSpan SessionRefreshMargin = TimeSpan.FromHours(1.0);

	private static readonly TimeSpan KeyResetCooldown = TimeSpan.FromHours(1.0);

	private readonly Func<DateTimeOffset> _clock = clock ?? ((Func<DateTimeOffset>)(() => DateTimeOffset.UtcNow));

	private readonly ITransparencySink _transparency = transparency ?? TransparencySink.None;

	private DateTimeOffset _lastKeyReset = DateTimeOffset.MinValue;

	public string? CurrentTier => keys.Load()?.Tier;

	public async Task<bool> EnsureRegisteredAsync(string pluginVersion, CancellationToken ct)
	{
		if ((object)keys.Load() != null)
		{
			Record("authentication", "registration", "cached", "ok", "Stored registration is present.", new
			{
				registered = true
			});
			return true;
		}
		using HttpResponseMessage response = await SendUnsignedAsync(HttpMethod.Post, "/v1/auth/register", new RegisterRequest(2, pluginVersion), ct);
		if (!response.IsSuccessStatusCode)
		{
			Record("authentication", "registration", "result", "rejected", "Registration request was rejected.", new
			{
				statusCode = (int)response.StatusCode
			});
			return false;
		}
		RegisterResponse registerResponse = await ReadAsync<RegisterResponse>(response, ct);
		if ((object)registerResponse == null)
		{
			Record("authentication", "registration", "result", "invalid", "Registration response could not be decoded.", new
			{
				statusCode = (int)response.StatusCode
			});
			return false;
		}
		keys.Save(new StoredCredentials(registerResponse.UploaderId, registerResponse.ApiKey, registerResponse.HmacSecret, null, null, "unverified"));
		Record("authentication", "registration", "result", "ok", "Registration identity stored.", new
		{
			registerResponse.UploaderId,
			tier = "unverified",
			apiKey = TransparencyRedactor.DescribeCredential(registerResponse.ApiKey),
			hmacSecret = TransparencyRedactor.DescribeCredential(registerResponse.HmacSecret)
		});
		return true;
	}

	public async Task<bool> EnsureSessionAsync(CancellationToken ct)
	{
		StoredCredentials creds = keys.Load();
		if ((object)creds == null)
		{
			return false;
		}
		if (creds.SessionToken != null)
		{
			DateTimeOffset? sessionExpiresAt = creds.SessionExpiresAt;
			if (sessionExpiresAt.HasValue)
			{
				DateTimeOffset valueOrDefault = sessionExpiresAt.GetValueOrDefault();
				if (valueOrDefault - DateTimeOffset.UtcNow > SessionRefreshMargin && creds.Tier != null)
				{
					Record("authentication", "session", "cached", "ok", "Current session remains valid.", new
					{
						creds.UploaderId,
						creds.Tier,
						creds.SessionExpiresAt,
						sessionToken = TransparencyRedactor.DescribeCredential(creds.SessionToken)
					});
					return true;
				}
			}
		}
		using HttpResponseMessage response = await SendSignedAsync("/v1/auth/session", new SessionRequest(2, creds.UploaderId, creds.ApiKey), creds, null, ct);
		if (!response.IsSuccessStatusCode)
		{
			bool flag = response.StatusCode == HttpStatusCode.Unauthorized;
			if (flag)
			{
				flag = await ReadErrorCodeAsync(response, ct) == "unknown_key";
			}
			if (flag && _clock() - _lastKeyReset >= KeyResetCooldown)
			{
				_lastKeyReset = _clock();
				keys.Delete();
				notice?.Invoke("Server no longer recognizes the stored identity; a fresh one will be registered automatically.");
			}
			Record("authentication", "session", "result", "rejected", "Session request was rejected.", new
			{
				creds.UploaderId,
				statusCode = (int)response.StatusCode
			});
			return false;
		}
		SessionResponse sessionResponse = await ReadAsync<SessionResponse>(response, ct);
		if ((object)sessionResponse == null)
		{
			Record("authentication", "session", "result", "invalid", "Session response could not be decoded.", new
			{
				creds.UploaderId,
				statusCode = (int)response.StatusCode
			});
			return false;
		}
		keys.Save(creds with
		{
			SessionToken = sessionResponse.Token,
			SessionExpiresAt = sessionResponse.ExpiresAt,
			Tier = sessionResponse.Tier
		});
		Record("authentication", "session", "result", "ok", "Session identity refreshed.", new
		{
			creds.UploaderId,
			sessionResponse.Tier,
			sessionResponse.ExpiresAt,
			sessionToken = TransparencyRedactor.DescribeCredential(sessionResponse.Token)
		});
		return true;
	}

	public async Task<EchoApiResult> IngestAsync(IngestBatch batch, CancellationToken ct)
	{
		StoredCredentials creds = keys.Load();
		if (creds?.SessionToken == null)
		{
			return new EchoApiResult(Success: false, 0);
		}
		int firstStatus;
		using (HttpResponseMessage httpResponseMessage = await SendSignedAsync("/v1/ingest", batch, creds, creds.SessionToken, ct))
		{
			if (httpResponseMessage.StatusCode != HttpStatusCode.Unauthorized)
			{
				return new EchoApiResult(httpResponseMessage.IsSuccessStatusCode, (int)httpResponseMessage.StatusCode);
			}
			firstStatus = (int)httpResponseMessage.StatusCode;
		}
		keys.Save(creds with
		{
			SessionToken = null,
			SessionExpiresAt = null
		});
		if (!(await EnsureSessionAsync(ct)))
		{
			return new EchoApiResult(Success: false, firstStatus);
		}
		creds = keys.Load();
		using HttpResponseMessage httpResponseMessage2 = await SendSignedAsync("/v1/ingest", batch, creds, creds.SessionToken, ct);
		return new EchoApiResult(httpResponseMessage2.IsSuccessStatusCode, (int)httpResponseMessage2.StatusCode);
	}

	public async Task<bool> AppealAsync(string? note, CancellationToken ct)
	{
		StoredCredentials storedCredentials = keys.Load();
		if ((object)storedCredentials == null)
		{
			return false;
		}
		if (note != null && note.Length > 500)
		{
			note = note.Substring(0, 500);
		}
		using HttpResponseMessage httpResponseMessage = await SendSignedAsync("/v1/appeals", new AppealRequest(note), storedCredentials, storedCredentials.SessionToken, ct);
		return httpResponseMessage.IsSuccessStatusCode;
	}

	public async Task<VerifyStartResult> VerifyStartAsync(VerifyStartRequest req, CancellationToken ct)
	{
		StoredCredentials storedCredentials = keys.Load();
		if ((object)storedCredentials == null)
		{
			return new VerifyStartResult(null, "not_registered");
		}
		using HttpResponseMessage response = await SendSignedAsync("/v1/auth/verify/start", req, storedCredentials, null, ct);
		if (response.IsSuccessStatusCode)
		{
			VerifyStartResponse verifyStartResponse = await ReadAsync<VerifyStartResponse>(response, ct);
			return ((object)verifyStartResponse == null) ? new VerifyStartResult(null, "unreachable") : new VerifyStartResult(verifyStartResponse, null);
		}
		return new VerifyStartResult(null, (await ReadErrorCodeAsync(response, ct)) ?? "unreachable");
	}

	public async Task<VerifyCompleteResponse?> VerifyCompleteAsync(CancellationToken ct)
	{
		StoredCredentials storedCredentials = keys.Load();
		if ((object)storedCredentials == null)
		{
			return null;
		}
		using HttpResponseMessage response = await SendSignedAsync("/v1/auth/verify/complete", new VerifyCompleteRequest(2), storedCredentials, null, ct);
		if (response.IsSuccessStatusCode)
		{
			return await ReadAsync<VerifyCompleteResponse>(response, ct);
		}
		string text = await ReadErrorCodeAsync(response, ct);
		return (text == null) ? null : new VerifyCompleteResponse(Verified: false, text);
	}

	private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response, CancellationToken ct)
	{
		ErrorResponse errorResponse = await ReadAsync<ErrorResponse>(response, ct);
		if ((object)errorResponse != null)
		{
			string error = errorResponse.Error;
			if (error != null && error.Length > 0)
			{
				return errorResponse.Error;
			}
		}
		return (response.StatusCode == HttpStatusCode.TooManyRequests) ? "rate_limited" : null;
	}

	public async Task<LinkStartResult> LinkStartAsync(LinkStartRequest req, CancellationToken ct)
	{
		StoredCredentials storedCredentials = keys.Load();
		if ((object)storedCredentials == null)
		{
			return new LinkStartResult(null, new LinkStartError("not_registered"));
		}
		using HttpResponseMessage response = await SendSignedAsync("/v1/claims/link/start", req, storedCredentials, null, ct);
		if (response.IsSuccessStatusCode)
		{
			LinkStartResponse linkStartResponse = await ReadAsync<LinkStartResponse>(response, ct);
			return ((object)linkStartResponse == null) ? new LinkStartResult(null, new LinkStartError("unreachable")) : new LinkStartResult(linkStartResponse, null);
		}
		LinkStartError linkStartError = await ReadAsync<LinkStartError>(response, ct);
		LinkStartError error2;
		if ((object)linkStartError != null)
		{
			string error = linkStartError.Error;
			if (error != null && error.Length > 0)
			{
				error2 = linkStartError;
				goto IL_0275;
			}
		}
		error2 = new LinkStartError("unreachable");
		goto IL_0275;
		IL_0275:
		return new LinkStartResult(null, error2);
	}

	public async Task<ConfigResponse?> GetConfigAsync(CancellationToken ct)
	{
		using HttpResponseMessage response = await SendUnsignedAsync(HttpMethod.Get, "/v1/config", null, ct);
		return (!response.IsSuccessStatusCode) ? null : (await ReadAsync<ConfigResponse>(response, ct));
	}

	public async Task<ScanTargetsResponse?> GetScanTargetsAsync(uint worldId, CancellationToken ct)
	{
		StoredCredentials storedCredentials = keys.Load();
		if ((object)storedCredentials == null)
		{
			return null;
		}
		using HttpResponseMessage response = await SendSignedAsync("/v1/scan-targets", new ScanTargetsRequest(2, worldId, 1), storedCredentials, null, ct);
		return (!response.IsSuccessStatusCode) ? null : (await ReadAsync<ScanTargetsResponse>(response, ct));
	}

	public async Task<ScannerStatsResponse?> GetScannerStatsAsync(CancellationToken ct)
	{
		StoredCredentials storedCredentials = keys.Load();
		if ((object)storedCredentials == null)
		{
			return null;
		}
		using HttpResponseMessage response = await SendSignedAsync("/v1/scanner/stats", new ScannerStatsRequest(2), storedCredentials, null, ct);
		return (!response.IsSuccessStatusCode) ? null : (await ReadAsync<ScannerStatsResponse>(response, ct));
	}

	private async Task<HttpResponseMessage> SendSignedAsync(string path, object body, StoredCredentials creds, string? session, CancellationToken ct)
	{
		string s = JsonSerializer.Serialize(body, body.GetType(), WireJson.Options);
		byte[] bytes = Encoding.UTF8.GetBytes(s);
		long unixTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		string text = HmacSigner.NewNonce();
		string canonical = HmacSigner.Canonical("POST", path, HmacSigner.Sha256Hex(bytes), unixTimestamp, text);
		byte[] hmacSecret = Convert.FromBase64String(creds.HmacSecretBase64);
		HttpRequestMessage httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, path)
		{
			Content = new ByteArrayContent(bytes)
		};
		httpRequestMessage.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
		{
			CharSet = "utf-8"
		};
		httpRequestMessage.Headers.Add("X-Echo-KeyId", creds.UploaderId);
		httpRequestMessage.Headers.Add("X-Echo-Timestamp", unixTimestamp.ToString());
		httpRequestMessage.Headers.Add("X-Echo-Nonce", text);
		string signature = HmacSigner.Sign(hmacSecret, canonical);
		httpRequestMessage.Headers.Add("X-Echo-Signature", signature);
		if (session != null)
		{
			httpRequestMessage.Headers.Add("X-Echo-Session", session);
		}
		Stopwatch stopwatch = Stopwatch.StartNew();
		try
		{
			HttpResponseMessage response = await http.SendAsync(httpRequestMessage, ct);
			stopwatch.Stop();
			Record("signing", OperationFor(path), "dispatched", "generated", "Signed request dispatched.", new
			{
				method = "POST",
				path,
				bodyHash = HmacSigner.Sha256Hex(bytes),
				timestamp = unixTimestamp,
				nonce = text,
				canonicalRequest = canonical,
				signature,
				headers = TransparencyRedactor.RedactHeaders(RequestHeaders(httpRequestMessage))
			});
			await RecordHttpResponseAsync(httpRequestMessage, response, s, stopwatch.Elapsed, ct);
			return response;
		}
		catch (Exception ex)
		{
			stopwatch.Stop();
			Record("http", OperationFor(path), "exception", "error", "HTTP request failed.", new
			{
				method = "POST",
				path,
				requestBody = JsonForObservation(s),
				durationMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
				exceptionType = ex.GetType().FullName,
				ex.Message
			});
			throw;
		}
	}

	private async Task<HttpResponseMessage> SendUnsignedAsync(HttpMethod method, string path, object? body, CancellationToken ct)
	{
		string? bodyJson = body == null ? null : JsonSerializer.Serialize(body, body.GetType(), WireJson.Options);
		using HttpRequestMessage request = new HttpRequestMessage(method, path);
		if (bodyJson != null)
		{
			request.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
		}
		Stopwatch stopwatch = Stopwatch.StartNew();
		try
		{
			HttpResponseMessage response = await http.SendAsync(request, ct);
			stopwatch.Stop();
			await RecordHttpResponseAsync(request, response, bodyJson, stopwatch.Elapsed, ct);
			return response;
		}
		catch (Exception ex)
		{
			stopwatch.Stop();
			Record("http", OperationFor(path), "exception", "error", "HTTP request failed.", new
			{
				method = method.Method,
				path,
				requestBody = bodyJson == null ? (JsonElement?)null : JsonForObservation(bodyJson),
				durationMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
				exceptionType = ex.GetType().FullName,
				ex.Message
			});
			throw;
		}
	}

	private async Task RecordHttpResponseAsync(HttpRequestMessage request, HttpResponseMessage response, string? requestBody, TimeSpan duration, CancellationToken ct)
	{
		byte[] responseBytes = await response.Content.ReadAsByteArrayAsync(ct);
		string responseBody = Encoding.UTF8.GetString(responseBytes);
		MediaTypeHeaderValue? contentType = response.Content.Headers.ContentType;
		response.Content = new ByteArrayContent(responseBytes);
		if (contentType != null)
		{
			response.Content.Headers.ContentType = contentType;
		}
		string path = request.RequestUri?.IsAbsoluteUri == true ? request.RequestUri.AbsolutePath : request.RequestUri?.OriginalString ?? "";
		bool sensitiveRequest = path.StartsWith("/v1/auth/", StringComparison.Ordinal);
		bool sensitiveCodeResponse = path == "/v1/auth/verify/start" || path == "/v1/claims/link/start";
		Record("http", OperationFor(path), "response", response.IsSuccessStatusCode ? "ok" : "rejected", "HTTP exchange completed.", new
		{
			method = request.Method.Method,
			path,
			headers = TransparencyRedactor.RedactHeaders(RequestHeaders(request)),
			requestBody = requestBody == null ? (JsonElement?)null : JsonForObservation(requestBody),
			requestBodyRaw = requestBody == null || sensitiveRequest ? null : requestBody,
			statusCode = (int)response.StatusCode,
			responseBody = JsonForObservation(responseBody, sensitiveCodeResponse),
			responseBodyRaw = sensitiveRequest || sensitiveCodeResponse ? null : responseBody,
			durationMilliseconds = duration.TotalMilliseconds
		});
	}

	private static IReadOnlyDictionary<string, string> RequestHeaders(HttpRequestMessage request)
	{
		Dictionary<string, string> headers = request.Headers.ToDictionary(value => value.Key, value => string.Join(",", value.Value), StringComparer.OrdinalIgnoreCase);
		if (request.Content != null)
		{
			foreach (var header in request.Content.Headers)
			{
				headers[header.Key] = string.Join(",", header.Value);
			}
		}
		return headers;
	}

	private static JsonElement JsonForObservation(string json, bool redactCode = false)
	{
		try
		{
			return TransparencyRedactor.RedactJson(
				json,
				redactCode ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "code" } : null);
		}
		catch (JsonException)
		{
			return TransparencyJson.ToElement(json);
		}
	}

	private static string OperationFor(string path) => path.Trim('/').Replace("v1/", "", StringComparison.Ordinal).Replace('/', '.');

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

	private static async Task<T?> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct) where T : class
	{
		try
		{
			return JsonSerializer.Deserialize<T>(await response.Content.ReadAsStringAsync(ct), WireJson.Options);
		}
		catch (JsonException)
		{
			return null;
		}
	}

	private static StringContent JsonBody<T>(T value)
	{
		return new StringContent(JsonSerializer.Serialize(value, WireJson.Options), Encoding.UTF8, "application/json");
	}
}
