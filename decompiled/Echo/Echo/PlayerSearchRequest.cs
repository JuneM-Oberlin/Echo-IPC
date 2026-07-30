using System;
using System.Runtime.CompilerServices;
using Dalamud.Plugin.Services;
using Echo.Core;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace Echo;

internal static class PlayerSearchRequest
{
	private const int ExpectedSize = 400;

	private const int OffLocationCount = 208;

	private const int OffJobMask = 216;

	private const int OffLevelMin = 224;

	private const int OffLevelMax = 226;

	private const int OffGrandCompanyMask = 232;

	private const int OffLanguageMask = 240;

	private const int OffOnlineStatusMask = 248;

	private const int OffLocationIds = 256;

	private const int OffName = 356;

	private const int OffLocationGroups = 386;

	private static readonly ushort[] AllSearchAreas = new ushort[34]
	{
		500, 502, 501, 506, 507, 504, 505, 503, 512, 508,
		510, 4136, 511, 4137, 514, 513, 515, 3745, 3741, 4138,
		3744, 3740, 4515, 4511, 4512, 4514, 516, 517, 518, 509,
		3742, 3743, 4513, 519
	};

	public unsafe static FireResult Fire(SweepTarget target, IPluginLog log)
	{
		if (Unsafe.SizeOf<InfoProxySearch>() != 400)
		{
			log.Warning($"Echo auto-search disabled: InfoProxySearch size 0x{Unsafe.SizeOf<InfoProxySearch>():X} != 0x{400:X}");
			return FireResult.StructMismatch;
		}
		InfoModule* ptr = InfoModule.Instance();
		if (ptr == null)
		{
			return FireResult.ProxyUnavailable;
		}
		InfoProxySearch* infoProxyById = (InfoProxySearch*)ptr->GetInfoProxyById(InfoProxyId.PlayerSearch);
		if (infoProxyById == null)
		{
			return FireResult.ProxyUnavailable;
		}
		byte* ptr2 = (byte*)infoProxyById;
		ushort* ptr3 = (ushort*)ptr2 + 128;
		if (*ptr3 == 0)
		{
			for (int i = 0; i < AllSearchAreas.Length; i++)
			{
				ptr3[i] = AllSearchAreas[i];
			}
			ptr2[386] = 7;
			log.Info("Echo auto-search: armed the search-area list for this session");
		}
		ptr2[208] = 0;
		((long*)ptr2)[27] = (long)SearchJobBits.MaskFor(target.JobId);
		((short*)ptr2)[112] = (short)target.LevelMin;
		((short*)ptr2)[113] = (short)target.LevelMax;
		ptr2[232] = byte.MaxValue;
		ptr2[240] = byte.MaxValue;
		((long*)ptr2)[31] = 0L;
		ptr2[356] = 0;
		bool flag = ((InfoProxyInterface*)infoProxyById)->RequestData();
		log.Verbose($"Echo auto-search RequestData sent={flag} job {target.JobId} lv {target.LevelMin}-{target.LevelMax}");
		if (!flag)
		{
			return FireResult.NotSent;
		}
		return FireResult.Sent;
	}

	public unsafe static (int Count, byte SampleJob) ReadResultSummary()
	{
		InfoModule* ptr = InfoModule.Instance();
		if (ptr == null)
		{
			return (Count: 0, SampleJob: 0);
		}
		InfoProxyCommonList* infoProxyById = (InfoProxyCommonList*)ptr->GetInfoProxyById(InfoProxyId.PlayerSearch);
		if (infoProxyById == null)
		{
			return (Count: 0, SampleJob: 0);
		}
		int num = 0;
		byte item = 0;
		ReadOnlySpan<InfoProxyCommonList.CharacterData> charDataSpan = infoProxyById->CharDataSpan;
		for (int i = 0; i < charDataSpan.Length; i++)
		{
			ref readonly InfoProxyCommonList.CharacterData reference = ref charDataSpan[i];
			if (reference.ContentId != 0L)
			{
				if (num == 0)
				{
					item = reference.Job;
				}
				num++;
			}
		}
		return (Count: num, SampleJob: item);
	}
}
