using System.Text.Json.Serialization;

namespace Echo.Wire;

public record ScannerStatsResponse(long LifetimeSightings, int WeekSightings, string WeekStart, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] ScannerBestWeek? BestWeek, int CharactersObserved, int CharactersContributed, int TerritoriesCovered, [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? PercentileBand, string ComputedAt);
