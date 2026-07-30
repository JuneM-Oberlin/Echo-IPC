using System;
using System.Threading;

namespace Echo.Core;

public enum TransparencyDiagnosticsMode
{
    Restricted,
    Expanded,
}

public sealed class TransparencyExposureState
{
    private const int ExpandedFlag = 1;
    private const int ConfirmationPendingFlag = 2;
    private int _state;

    internal Action? BeforeConfirmEnableForTest { get; set; }

    public TransparencyDiagnosticsMode Mode =>
        (Volatile.Read(ref _state) & ExpandedFlag) == 0
            ? TransparencyDiagnosticsMode.Restricted
            : TransparencyDiagnosticsMode.Expanded;

    public bool ConfirmationPending =>
        (Volatile.Read(ref _state) & ConfirmationPendingFlag) != 0;

    public void RequestEnable() => Interlocked.Or(ref _state, ConfirmationPendingFlag);

    public bool ConfirmEnable()
    {
        while (true)
        {
            int observed = Volatile.Read(ref _state);
            if ((observed & ConfirmationPendingFlag) == 0)
            {
                return false;
            }

            BeforeConfirmEnableForTest?.Invoke();
            int next = (observed | ExpandedFlag) & ~ConfirmationPendingFlag;
            if (Interlocked.CompareExchange(ref _state, next, observed) == observed)
            {
                return (observed & ExpandedFlag) == 0;
            }
        }
    }

    public void CancelEnable()
    {
        while (true)
        {
            int observed = Volatile.Read(ref _state);
            int next = observed & ~ConfirmationPendingFlag;
            if (Interlocked.CompareExchange(ref _state, next, observed) == observed)
            {
                return;
            }
        }
    }

    public bool DisableExpanded()
    {
        int previous = Interlocked.Exchange(ref _state, 0);
        return (previous & ExpandedFlag) != 0;
    }
}
