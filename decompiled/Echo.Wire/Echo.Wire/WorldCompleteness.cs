namespace Echo.Wire;

public record WorldCompleteness(int WorldId, int Indexed, int? EstimatedPopulation, double? CompletenessPct, double? NoveltyPct);
