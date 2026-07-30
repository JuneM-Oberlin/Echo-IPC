using System;

namespace Echo.Core;

public interface ITransparencyCallGates
{
    void RegisterFunction(string name, Func<string> callback);
    void RegisterPagedFunction(string name, Func<long, int, string> callback);
    void RegisterAction(string name, Action callback);
    void RegisterEvent(string name);
    void SendEvent(string name, string payload);
    void StopEvent(string name);
    void UnregisterFunction(string name);
    void UnregisterAction(string name);
}
