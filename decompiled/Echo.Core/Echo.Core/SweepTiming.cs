using System;
using System.Collections.Generic;

namespace Echo.Core;

public sealed record SweepTiming(TimeSpan MinInterval, TimeSpan MaxInterval, TimeSpan SettleDelay, int DrillThreshold, int PauseEvery, TimeSpan PauseMin, TimeSpan PauseMax)
{
	public static readonly SweepTiming Default = new SweepTiming(TimeSpan.FromSeconds(30.0), TimeSpan.FromSeconds(60.0), TimeSpan.FromSeconds(5.0), 195, 12, TimeSpan.FromMinutes(2.0), TimeSpan.FromMinutes(5.0));

	public static readonly IReadOnlyList<(ushort Min, ushort Max)> LevelBands = new(ushort, ushort)[5]
	{
		(1, 20),
		(21, 40),
		(41, 60),
		(61, 80),
		(81, 100)
	};
}
