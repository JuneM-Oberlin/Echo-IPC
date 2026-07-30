namespace Echo.Core;

public readonly record struct SweepTarget(byte JobId, ushort LevelMin, ushort LevelMax);
