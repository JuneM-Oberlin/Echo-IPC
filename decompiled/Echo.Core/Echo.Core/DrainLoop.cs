using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Echo.Wire;

namespace Echo.Core;

public sealed class DrainLoop(Outbox outbox, EchoApiClient client, BackoffPolicy backoff, PluginState state, Func<DateTimeOffset>? clock = null, HealthLog? health = null, SessionTracker? session = null, ITransparencySink? transparency = null)
{
	private readonly Func<DateTimeOffset> _clock = clock ?? ((Func<DateTimeOffset>)(() => DateTimeOffset.UtcNow));

	private readonly long _sessionGeneration = session?.Generation ?? 0;

	private readonly long _healthEpoch = health?.Epoch ?? 0;

	private DateTimeOffset _lastConfigFetch;

	private readonly ITransparencySink _transparency = transparency ?? TransparencySink.None;

	public TimeSpan IdleDelay { get; set; } = TimeSpan.FromSeconds(10.0);

	public TimeSpan DisabledDelay { get; set; } = TimeSpan.FromSeconds(60.0);

	public TimeSpan ConfigRefreshInterval { get; set; } = TimeSpan.FromMinutes(15.0);

	public Action<ConfigResponse>? OnConfig { get; set; }

	public bool LastConfigPending { get; private set; } = true;

	public TimeSpan? ServerCadence { get; private set; }

	public async Task RunAsync(string pluginVersion, CancellationToken ct)
	{
		_ = 7;
		try
		{
			Record("batch", "drain-loop", "started", "ok", "Upload drain loop started.", new
			{
				pluginVersion
			});
			await FetchConfigAsync(pluginVersion, ct);
			_lastConfigFetch = _clock();
			while (!ct.IsCancellationRequested)
			{
				try
				{
					if (_clock() - _lastConfigFetch >= ConfigRefreshInterval)
					{
						await FetchConfigAsync(pluginVersion, ct);
						_lastConfigFetch = _clock();
					}
					state.SetSightingsDropped(outbox.EvictedTotal);
					if (!state.Snapshot().ServerAllowsIngest)
					{
						Record("batch", "ingest-gate", "waiting", "disabled", "Server configuration currently disables ingest.", new
						{
							delayMilliseconds = DisabledDelay.TotalMilliseconds
						});
						state.SetServerBusy(v: false);
						await Task.Delay(DisabledDelay, ct);
						continue;
					}
					if (!backoff.ShouldAttempt(_clock()))
					{
						Record("batch", "backoff", "waiting", "deferred", "Upload attempt deferred by backoff.", backoff.Snapshot(_clock()));
						await Task.Delay(IdleDelay, ct);
						continue;
					}
					if (!(await client.EnsureRegisteredAsync(pluginVersion, ct)))
					{
						Record("authentication", "registration", "drain", "failed", "Drain could not establish registration.", new { pluginVersion });
						Fail("registration failed");
						continue;
					}
					if (!(await client.EnsureSessionAsync(ct)))
					{
						Record("authentication", "session", "drain", "failed", "Drain could not establish a session.", new { client.CurrentTier });
						state.SetRegistration(RegistrationStatus.Registered);
						Fail("session failed");
						continue;
					}
					PluginState pluginState = state;
					bool flag;
					switch (client.CurrentTier)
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
					pluginState.SetRegistration((!flag) ? RegistrationStatus.Registered : RegistrationStatus.Verified);
					IReadOnlyList<string> lines = outbox.Peek(200);
					if (lines.Count == 0)
					{
						state.SetServerBusy(v: false);
						await Task.Delay(IdleDelay, ct);
						continue;
					}
					List<Sighting> sightings = new List<Sighting>();
					foreach (string item in lines)
					{
						ct.ThrowIfCancellationRequested();
						try
						{
							Sighting sighting = JsonSerializer.Deserialize<Sighting>(item, WireJson.Options);
							if ((object)sighting != null)
							{
								sightings.Add(sighting);
							}
						}
						catch (JsonException)
						{
							Record("outbox", "parse-line", "batching", "malformed", "Malformed outbox line skipped.", new
							{
								line = item
							});
						}
					}
					if (sightings.Count == 0)
					{
						state.SetOutboxDepth(outbox.Commit(lines.Count));
						continue;
					}
					PluginStateSnapshot pluginStateSnapshot = state.Snapshot();
					ReporterSelf reporter = pluginStateSnapshot.Reporter ?? new ReporterSelf(0, 0f, 0f, 0f);
					IngestBatch batch = new IngestBatch(2, pluginVersion, reporter, sightings, pluginStateSnapshot.AutoSearchEnabled);
					Record("batch", "ingest", "constructed", "ready", "Ingest batch constructed from queued sightings.", new
					{
						batch,
						sourceLineCount = lines.Count,
						validSightingCount = sightings.Count,
						reporterFallback = pluginStateSnapshot.Reporter == null
					});
					Record("batch", "ingest", "dispatch", "sent", "Ingest batch dispatched.", new
					{
						sightingCount = sightings.Count
					});
					EchoApiResult echoApiResult = await client.IngestAsync(batch, ct);
					if (echoApiResult.Success)
					{
						int outboxDepth = outbox.Commit(lines.Count);
						backoff.RecordSuccess();
						state.SetLastUpload(_clock());
						session?.NoteUploaded(sightings.Count, _sessionGeneration);
						health?.MarkRecovered(_healthEpoch);
						state.IncrementSessionUploaded(sightings.Count);
						state.SetError(null);
						state.SetServerBusy(v: false);
						state.SetOutboxDepth(outboxDepth);
						Record("batch", "ingest", "result", "accepted", "Ingest batch accepted and source lines committed.", new
						{
							statusCode = echoApiResult.StatusCode,
							committedSourceLines = lines.Count,
							uploadedSightings = sightings.Count,
							outboxDepth
						});
					}
					else if (echoApiResult.StatusCode == 429)
					{
						backoff.RecordBusy(_clock());
						state.SetServerBusy(v: true);
						state.SetError(null);
						Record("batch", "ingest", "result", "rate_limited", "Ingest batch retained after server rate limit.", new
						{
							statusCode = echoApiResult.StatusCode,
							backoff = backoff.Snapshot(_clock())
						});
					}
					else
					{
						Record("batch", "ingest", "result", "rejected", "Ingest batch retained after upload failure.", new
						{
							statusCode = echoApiResult.StatusCode
						});
						Fail($"upload failed ({echoApiResult.StatusCode})");
					}
				}
				catch (OperationCanceledException) when (ct.IsCancellationRequested)
				{
					Record("batch", "drain-loop", "stopping", "cancelled", "Upload drain loop cancellation observed.", new { });
					break;
				}
				catch (Exception ex3)
				{
					Record("errors", "drain-loop", "iteration", "error", "Upload drain iteration failed.", new
					{
						exceptionType = ex3.GetType().FullName,
						ex3.Message
					});
					Fail(ex3.Message);
				}
			}
		}
		catch (OperationCanceledException)
		{
		}
	}

	private async Task FetchConfigAsync(string pluginVersion, CancellationToken ct)
	{
		Record("configuration", "fetch", "dispatch", "sent", "Server configuration requested.", new { pluginVersion });
		try
		{
			ConfigResponse configResponse = await client.GetConfigAsync(ct);
			if ((object)configResponse != null)
			{
				Version result;
				Version result2;
				bool flag = Version.TryParse(pluginVersion, out result) && Version.TryParse(configResponse.MinPluginVersion, out result2) && result >= result2;
				state.SetServerAllowsIngest(configResponse.IngestEnabled && flag);
				ServerCadence = TimeSpan.FromSeconds((double)configResponse.CaptureCadenceSeconds);
				OnConfig?.Invoke(configResponse);
				Record("configuration", "fetch", "result", "applied", "Server configuration applied.", new
				{
					configResponse,
					serverAllowsIngest = state.Snapshot().ServerAllowsIngest
				});
			}
		}
		catch (Exception ex) when (!ct.IsCancellationRequested)
		{
			Record("configuration", "fetch", "result", "error", "Server configuration request failed.", new
			{
				exceptionType = ex.GetType().FullName,
				ex.Message
			});
		}
		finally
		{
			LastConfigPending = false;
		}
	}

	private void Fail(string message)
	{
		backoff.RecordFailure(_clock());
		state.SetError(message);
		state.SetServerBusy(v: false);
		health?.Record(message, _healthEpoch);
		Record("health", "upload", "failure", "error", message, new
		{
			message,
			backoff = backoff.Snapshot(_clock())
		});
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
}
