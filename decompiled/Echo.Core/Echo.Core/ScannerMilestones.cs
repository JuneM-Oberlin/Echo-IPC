using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Echo.Core;

public static class ScannerMilestones
{
	private static readonly MilestoneTier[] SightingTiers = new MilestoneTier[6]
	{
		new MilestoneTier("Scout", 10000L),
		new MilestoneTier("Surveyor", 100000L),
		new MilestoneTier("Cartographer", 500000L),
		new MilestoneTier("Atlas", 1000000L),
		new MilestoneTier("Luminary", 2500000L),
		new MilestoneTier("Legend", 5000000L)
	};

	private static readonly MilestoneTier[] CharacterTiers = new MilestoneTier[5]
	{
		new MilestoneTier("Spotter", 100L),
		new MilestoneTier("Pathfinder", 1000L),
		new MilestoneTier("Trailblazer", 5000L),
		new MilestoneTier("Vanguard", 10000L),
		new MilestoneTier("Pioneer", 25000L)
	};

	private static readonly MilestoneTier[] TerritoryTiers = new MilestoneTier[4]
	{
		new MilestoneTier("Wanderer", 10L),
		new MilestoneTier("Explorer", 25L),
		new MilestoneTier("Voyager", 50L),
		new MilestoneTier("Worldwalker", 100L)
	};

	private static readonly long[] SightingMarks = SightingTiers.Select((MilestoneTier t) => t.Threshold).ToArray();

	private static readonly long[] CharacterMarks = CharacterTiers.Select((MilestoneTier t) => t.Threshold).ToArray();

	private static readonly long[] TerritoryMarks = TerritoryTiers.Select((MilestoneTier t) => t.Threshold).ToArray();

	public static MilestoneProgress Progress(ScannerTrack track, long value)
	{
		object obj = track switch
		{
			ScannerTrack.Sightings => SightingTiers, 
			ScannerTrack.Characters => CharacterTiers, 
			_ => TerritoryTiers, 
		};
		MilestoneTier milestoneTier = null;
		MilestoneTier milestoneTier2 = null;
		MilestoneTier[] array = (MilestoneTier[])obj;
		foreach (MilestoneTier milestoneTier3 in array)
		{
			if (value >= milestoneTier3.Threshold)
			{
				milestoneTier = milestoneTier3;
				continue;
			}
			milestoneTier2 = milestoneTier3;
			break;
		}
		if ((object)milestoneTier2 == null)
		{
			return new MilestoneProgress(milestoneTier, null, 1f);
		}
		long num = milestoneTier?.Threshold ?? 0;
		float value2 = (float)((double)(value - num) / (double)(milestoneTier2.Threshold - num));
		return new MilestoneProgress(milestoneTier, milestoneTier2, Math.Clamp(value2, 0f, 1f));
	}

	public static IReadOnlyList<string> Lines(long lifetimeSightings, long charactersContributed, long territoriesCovered)
	{
		List<string> list = new List<string>(3);
		Add(list, lifetimeSightings, SightingMarks, "lifetime sightings");
		Add(list, charactersContributed, CharacterMarks, "characters first added to the census by you");
		Add(list, territoriesCovered, TerritoryMarks, "territories covered");
		return list;
	}

	private static void Add(List<string> lines, long value, long[] marks, string label)
	{
		long num = marks.LastOrDefault((long m) => value >= m);
		long num2 = marks.FirstOrDefault((long m) => value < m);
		string value2 = num.ToString("N0", CultureInfo.InvariantCulture);
		string value3 = num2.ToString("N0", CultureInfo.InvariantCulture);
		if (num > 0)
		{
			lines.Add((num2 > 0) ? $"Past the {value2} {label} mark. Next: {value3}." : $"Past the {value2} {label} mark.");
		}
		else if (num2 > 0)
		{
			lines.Add($"Next milestone: {value3} {label}.");
		}
	}
}
