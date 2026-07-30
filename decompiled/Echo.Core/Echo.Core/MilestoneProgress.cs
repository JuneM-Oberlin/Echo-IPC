namespace Echo.Core;

public sealed record MilestoneProgress(MilestoneTier? Reached, MilestoneTier? Next, float Fraction);
