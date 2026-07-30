using System;

namespace Echo.Core;

public sealed record SessionSnapshot(bool Active, int SightingsUploaded, int NewCharacters, int ZonesVisited, TimeSpan Uptime, double? SightingsPerMinute);
