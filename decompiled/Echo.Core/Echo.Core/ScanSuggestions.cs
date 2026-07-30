using System.Collections.Generic;
using System.Linq;
using Echo.Wire;

namespace Echo.Core;

public static class ScanSuggestions
{
	public const double WorldGapRatio = 1.5;

	public static IReadOnlyList<ScanSuggestion> Build(ScanTargetsResponse data, uint currentWorldId, int maxCount = 3)
	{
		List<ScanSuggestion> list = new List<ScanSuggestion>(maxCount);
		WorldCompleteness? worldCompleteness = data.DcWorlds.FirstOrDefault((WorldCompleteness w) => w.WorldId == (int)currentWorldId);
		WorldCompleteness worldCompleteness2 = (from w in data.DcWorlds
			where w.WorldId != (int)currentWorldId && w.NoveltyPct.HasValue
			orderby w.NoveltyPct.Value descending
			select w).FirstOrDefault();
		double? num = worldCompleteness?.NoveltyPct;
		if (num.HasValue)
		{
			double valueOrDefault = num.GetValueOrDefault();
			num = worldCompleteness2?.NoveltyPct;
			if (num.HasValue)
			{
				double valueOrDefault2 = num.GetValueOrDefault();
				if (valueOrDefault > 0.0 && valueOrDefault2 >= valueOrDefault * 1.5)
				{
					list.Add(new WorldSuggestion(worldCompleteness2.WorldId, valueOrDefault2, valueOrDefault));
				}
			}
		}
		foreach (ScanTarget item in data.Targets.OrderByDescending((ScanTarget t) => t.NewPlayers7d))
		{
			if (list.Count >= maxCount)
			{
				break;
			}
			list.Add(new ZoneSuggestion(item.TerritoryId, item.NewPlayers7d));
		}
		return list;
	}
}
