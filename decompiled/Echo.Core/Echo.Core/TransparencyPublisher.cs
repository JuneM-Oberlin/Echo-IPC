using System;

namespace Echo.Core;

public sealed class TransparencyPublisher
{
    private readonly Action<Exception> _onFailure;

    public TransparencyPublisher(Action<Exception> onFailure)
    {
        _onFailure = onFailure ?? throw new ArgumentNullException(nameof(onFailure));
    }

    public event Action<TransparencyEvent>? Published;

    public void Publish(TransparencyEvent value)
    {
        var handlers = Published;
        if (handlers == null)
        {
            return;
        }

        foreach (Action<TransparencyEvent> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(value);
            }
            catch (Exception exception)
            {
                _onFailure(exception);
            }
        }
    }
}
