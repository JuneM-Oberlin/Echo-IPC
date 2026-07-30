namespace Echo.Core;

public sealed record PersistedSettings(bool CaptureEnabled = true, bool SocialCaptureEnabled = true, bool NameCacheCaptureEnabled = true, bool SearchCaptureEnabled = true, bool ContextMenuLinkEnabled = true, bool AutoSearchEnabled = false, bool OverlayEnabled = false, bool OverlayClickThrough = false, bool OverlayLocked = false);
