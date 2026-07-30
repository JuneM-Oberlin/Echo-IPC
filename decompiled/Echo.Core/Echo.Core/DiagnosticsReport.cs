using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Echo.Core;

public static class DiagnosticsReport
{
	public static string Build(string pluginVersion, PluginStateSnapshot snap, SessionSnapshot session, IReadOnlyList<HealthEntry> problems, DateTimeOffset now)
	{
		StringBuilder stringBuilder = new StringBuilder();
		CultureInfo invariantCulture = CultureInfo.InvariantCulture;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder3 = stringBuilder2;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(20, 2, stringBuilder2);
		handler.AppendLiteral("Echo ");
		handler.AppendFormatted(pluginVersion);
		handler.AppendLiteral(" diagnostics · ");
		handler.AppendFormatted(now.ToString("u", invariantCulture));
		stringBuilder3.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder4 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(14, 1, stringBuilder2);
		handler.AppendLiteral("registration: ");
		handler.AppendFormatted(snap.Registration);
		stringBuilder4.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder5 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(17, 2, stringBuilder2);
		handler.AppendLiteral("state: ");
		handler.AppendFormatted(snap.AwaitingLogin ? "logged out" : (snap.Standby ? "standby" : "active"));
		handler.AppendLiteral(", capture ");
		handler.AppendFormatted(snap.CaptureEnabled ? "on" : "off");
		stringBuilder5.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder6 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(8, 1, stringBuilder2);
		handler.AppendLiteral("ingest: ");
		handler.AppendFormatted(snap.ServerAllowsIngest ? "accepting" : "disabled by server");
		stringBuilder6.AppendLine(ref handler);
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder7 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(13, 1, stringBuilder2);
		handler.AppendLiteral("server busy: ");
		handler.AppendFormatted(snap.ServerBusy ? "yes (429, queueing)" : "no");
		stringBuilder7.AppendLine(ref handler);
		stringBuilder.AppendLine($"outbox: {snap.OutboxDepth} pending" + ((snap.SightingsDropped > 0) ? (", " + snap.SightingsDropped.ToString("N0", invariantCulture) + " dropped") : ""));
		DateTimeOffset? lastUploadAt = snap.LastUploadAt;
		stringBuilder.AppendLine("last upload: " + ((!lastUploadAt.HasValue) ? "never" : lastUploadAt.GetValueOrDefault().UtcDateTime.ToString("s", invariantCulture)));
		stringBuilder2 = stringBuilder;
		StringBuilder stringBuilder8 = stringBuilder2;
		handler = new StringBuilder.AppendInterpolatedStringHandler(33, 3, stringBuilder2);
		handler.AppendLiteral("session: ");
		handler.AppendFormatted(session.SightingsUploaded.ToString("N0", invariantCulture));
		handler.AppendLiteral(" sightings, ");
		handler.AppendFormatted(session.ZonesVisited);
		handler.AppendLiteral(" zones, up ");
		handler.AppendFormatted((int)session.Uptime.TotalMinutes);
		handler.AppendLiteral("m");
		stringBuilder8.AppendLine(ref handler);
		string lastError = snap.LastError;
		if (lastError != null)
		{
			stringBuilder2 = stringBuilder;
			StringBuilder stringBuilder9 = stringBuilder2;
			handler = new StringBuilder.AppendInterpolatedStringHandler(15, 1, stringBuilder2);
			handler.AppendLiteral("current error: ");
			handler.AppendFormatted(lastError);
			stringBuilder9.AppendLine(ref handler);
		}
		if (problems.Count == 0)
		{
			stringBuilder.AppendLine("recent problems: none");
		}
		else
		{
			stringBuilder.AppendLine("recent problems:");
			foreach (HealthEntry problem in problems)
			{
				stringBuilder.AppendLine("  " + problem.At.UtcDateTime.ToString("s", invariantCulture) + " · " + problem.Description + (problem.Recovered ? " [recovered]" : ""));
			}
		}
		return stringBuilder.ToString();
	}
}
