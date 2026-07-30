using System;
using Echo.Wire;

namespace Echo.Core;

public record PluginStateSnapshot(RegistrationStatus Registration, int OutboxDepth, DateTimeOffset? LastUploadAt, string? LastError, bool CaptureEnabled, bool ServerAllowsIngest, ReporterSelf? Reporter = null, bool SocialCaptureEnabled = true, bool NameCacheCaptureEnabled = true, bool ContextMenuLinkEnabled = true, bool Standby = false, bool SearchCaptureEnabled = true, int SessionSightingsUploaded = 0, bool AutoSearchEnabled = false, bool AwaitingLogin = false, bool ServerBusy = false, long SightingsDropped = 0L, bool OverlayEnabled = false, bool OverlayClickThrough = false, bool OverlayLocked = false);
