namespace Echo.Wire;

public record ScanTargetsRequest(int ProtocolVersion, uint WorldId, int TargetsRevision = 0);
