using System.Collections.Generic;

namespace Echo.Wire;

public record ScanTargetsWorld(string GeneratedAt, int WorldId, List<ScanTarget> Targets);
