using System;

namespace Echo.Core;

public static class StatusHints
{
	public static readonly TimeSpan StallWindow = TimeSpan.FromMinutes(30.0);

	public static bool UploadsLookStalled(PluginStateSnapshot snap, DateTimeOffset now)
	{
		if (snap.OutboxDepth > 0 && snap.LastError == null && !snap.ServerBusy && snap.ServerAllowsIngest && !snap.Standby && !snap.AwaitingLogin)
		{
			DateTimeOffset? lastUploadAt = snap.LastUploadAt;
			if (lastUploadAt.HasValue)
			{
				DateTimeOffset valueOrDefault = lastUploadAt.GetValueOrDefault();
				return now - valueOrDefault > StallWindow;
			}
		}
		return false;
	}
}
