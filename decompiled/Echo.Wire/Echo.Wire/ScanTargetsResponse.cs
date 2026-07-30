using System.Collections.Generic;

namespace Echo.Wire;

public record ScanTargetsResponse(string GeneratedAt, int WorldId, int TargetsRevision, List<ScanTarget> Targets, List<WorldCompleteness> DcWorlds);
