namespace Echo.Core;

public static class SearchCapture
{
	public static CapturedPlayer? TryMap(ulong contentId, string name, ushort homeWorld, ushort currentWorld, ushort territoryId, byte jobId, byte grandCompany, string? fcTag, string? homeWorldName)
	{
		if (contentId == 0L || homeWorld == 0)
		{
			return null;
		}
		uint currentWorldId = ((currentWorld > 0) ? currentWorld : homeWorld);
		return new CapturedPlayer(contentId, name, homeWorld, currentWorldId, territoryId, 0f, 0f, 0f, jobId, 0, string.IsNullOrEmpty(fcTag) ? null : fcTag, null, "search", 0uL, 0, grandCompany, null, 0uL, 0uL, homeWorldName, 0, 0, 0);
	}
}
