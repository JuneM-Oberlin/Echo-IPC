using System.Collections.Generic;

namespace Echo.Core;

public static class SearchJobBits
{
	public static IReadOnlyList<byte> SearchableJobIds { get; } = BuildJobIds();

	public static ulong MaskFor(byte classJobRowId)
	{
		if (classJobRowId != 0)
		{
			return (ulong)(1L << classJobRowId - 1);
		}
		return 0uL;
	}

	private static byte[] BuildJobIds()
	{
		byte[] array = new byte[42];
		for (byte b = 1; b <= 42; b++)
		{
			array[b - 1] = b;
		}
		return array;
	}
}
