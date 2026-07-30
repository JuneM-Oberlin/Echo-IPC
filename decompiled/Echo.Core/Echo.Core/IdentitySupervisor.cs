using System;

namespace Echo.Core;

public sealed class IdentitySupervisor(Func<ulong> readLocalContentId, Func<ulong, bool> tryActivate, Action deactivate, Func<DateTimeOffset> clock)
{
	public static readonly TimeSpan LockRetryInterval = TimeSpan.FromSeconds(15.0);

	private DateTimeOffset _nextAttempt = DateTimeOffset.MinValue;

	public IdentityPhase Phase { get; private set; }

	public ulong ContentId { get; private set; }

	public void Tick()
	{
		ulong num = readLocalContentId();
		if (num == 0L)
		{
			if (Phase == IdentityPhase.Active)
			{
				deactivate();
			}
			Phase = IdentityPhase.LoggedOut;
			ContentId = 0uL;
			_nextAttempt = DateTimeOffset.MinValue;
			return;
		}
		if (Phase == IdentityPhase.Active)
		{
			if (num == ContentId)
			{
				return;
			}
			deactivate();
			Phase = IdentityPhase.LoggedOut;
		}
		if (num != ContentId)
		{
			_nextAttempt = DateTimeOffset.MinValue;
		}
		if (!(clock() < _nextAttempt))
		{
			ContentId = num;
			if (tryActivate(num))
			{
				Phase = IdentityPhase.Active;
				return;
			}
			Phase = IdentityPhase.WaitingForLock;
			_nextAttempt = clock() + LockRetryInterval;
		}
	}
}
