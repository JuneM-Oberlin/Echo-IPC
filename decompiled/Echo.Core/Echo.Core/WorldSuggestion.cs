namespace Echo.Core;

public sealed record WorldSuggestion(int WorldId, double TheirPct, double YourPct) : ScanSuggestion;
