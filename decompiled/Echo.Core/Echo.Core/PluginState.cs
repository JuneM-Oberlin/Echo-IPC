using System;
using Echo.Wire;

namespace Echo.Core;

public sealed class PluginState
{
	private readonly object _lock = new object();

	private PluginStateSnapshot _snapshot = new PluginStateSnapshot(RegistrationStatus.Unregistered, 0, null, null, CaptureEnabled: true, ServerAllowsIngest: true, null, SocialCaptureEnabled: true, NameCacheCaptureEnabled: true, ContextMenuLinkEnabled: true, Standby: false, SearchCaptureEnabled: true, 0, AutoSearchEnabled: false, AwaitingLogin: true, ServerBusy: false, 0L);

	public PluginStateSnapshot Snapshot()
	{
		lock (_lock)
		{
			return _snapshot;
		}
	}

	public void SetRegistration(RegistrationStatus v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				Registration = v
			};
		}
	}

	public void SetOutboxDepth(int v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				OutboxDepth = v
			};
		}
	}

	public void SetLastUpload(DateTimeOffset v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				LastUploadAt = v
			};
		}
	}

	public void SetError(string? v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				LastError = v
			};
		}
	}

	public void SetCaptureEnabled(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				CaptureEnabled = v
			};
		}
	}

	public void SetServerAllowsIngest(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				ServerAllowsIngest = v
			};
		}
	}

	public void SetReporter(ReporterSelf v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				Reporter = v
			};
		}
	}

	public void SetSocialCaptureEnabled(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				SocialCaptureEnabled = v
			};
		}
	}

	public void SetNameCacheCaptureEnabled(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				NameCacheCaptureEnabled = v
			};
		}
	}

	public void SetContextMenuLinkEnabled(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				ContextMenuLinkEnabled = v
			};
		}
	}

	public void SetStandby(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				Standby = v
			};
		}
	}

	public void SetSearchCaptureEnabled(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				SearchCaptureEnabled = v
			};
		}
	}

	public void IncrementSessionUploaded(int count)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				SessionSightingsUploaded = _snapshot.SessionSightingsUploaded + count
			};
		}
	}

	public void ResetSessionUploaded()
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				SessionSightingsUploaded = 0
			};
		}
	}

	public void SetAutoSearchEnabled(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				AutoSearchEnabled = v
			};
		}
	}

	public void SetAwaitingLogin(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				AwaitingLogin = v
			};
		}
	}

	public void SetServerBusy(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				ServerBusy = v
			};
		}
	}

	public void SetSightingsDropped(long v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				SightingsDropped = v
			};
		}
	}

	public void SetOverlayEnabled(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				OverlayEnabled = v
			};
		}
	}

	public void SetOverlayClickThrough(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				OverlayClickThrough = v
			};
		}
	}

	public void SetOverlayLocked(bool v)
	{
		lock (_lock)
		{
			_snapshot = _snapshot with
			{
				OverlayLocked = v
			};
		}
	}
}
