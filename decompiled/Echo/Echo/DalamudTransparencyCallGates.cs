using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Echo.Core;

namespace Echo;

public sealed class DalamudTransparencyCallGates : ITransparencyCallGates
{
    private readonly IDalamudPluginInterface _pluginInterface;
    private ICallGateProvider<string>? _capabilities;
    private ICallGateProvider<string>? _snapshot;
    private ICallGateProvider<long, int, string>? _events;
    private ICallGateProvider<object?>? _openUi;
    private ICallGateProvider<string, object?>? _event;
    private bool _eventEnabled;

    public DalamudTransparencyCallGates(IDalamudPluginInterface pluginInterface)
    {
        _pluginInterface = pluginInterface;
    }

    public void RegisterFunction(string name, Func<string> callback)
    {
        ICallGateProvider<string> provider = _pluginInterface.GetIpcProvider<string>(name);
        provider.RegisterFunc(callback);
        if (name == TransparencyIpcBridge.GetCapabilitiesChannel)
        {
            _capabilities = provider;
        }
        else if (name == TransparencyIpcBridge.GetSnapshotChannel)
        {
            _snapshot = provider;
        }
        else
        {
            throw new ArgumentException($"Unknown transparency function channel: {name}", nameof(name));
        }
    }

    public void RegisterPagedFunction(string name, Func<long, int, string> callback)
    {
        _events = _pluginInterface.GetIpcProvider<long, int, string>(name);
        _events.RegisterFunc(callback);
    }

    public void RegisterAction(string name, Action callback)
    {
        _openUi = _pluginInterface.GetIpcProvider<object?>(name);
        _openUi.RegisterAction(callback);
    }

    public void RegisterEvent(string name)
    {
        _event = _pluginInterface.GetIpcProvider<string, object?>(name);
        _eventEnabled = true;
    }

    public void SendEvent(string name, string payload)
    {
        if (_eventEnabled)
        {
            _event?.SendMessage(payload);
        }
    }

    public void StopEvent(string name)
    {
        _eventEnabled = false;
        _event = null;
    }

    public void UnregisterFunction(string name)
    {
        if (name == TransparencyIpcBridge.GetCapabilitiesChannel)
        {
            _capabilities?.UnregisterFunc();
            _capabilities = null;
        }
        else if (name == TransparencyIpcBridge.GetSnapshotChannel)
        {
            _snapshot?.UnregisterFunc();
            _snapshot = null;
        }
        else if (name == TransparencyIpcBridge.GetEventsChannel)
        {
            _events?.UnregisterFunc();
            _events = null;
        }
    }

    public void UnregisterAction(string name)
    {
        _openUi?.UnregisterAction();
        _openUi = null;
    }
}
