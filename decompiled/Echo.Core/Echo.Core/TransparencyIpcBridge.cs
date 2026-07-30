using System;
using System.Threading;
namespace Echo.Core;

public sealed class TransparencyIpcBridge : IDisposable
{
    private const string ProjectionFailureJson = "{\"schemaVersion\":1,\"error\":{\"code\":\"projection_failed\",\"message\":\"Transparency data could not be safely projected.\"}}";

    public const string GetCapabilitiesChannel = "Echo.Transparency.v1.GetCapabilities";
    public const string GetSnapshotChannel = "Echo.Transparency.v1.GetSnapshot";
    public const string GetEventsChannel = "Echo.Transparency.v1.GetEvents";
    public const string EventChannel = "Echo.Transparency.v1.Event";
    public const string OpenUiChannel = "Echo.Transparency.v1.OpenUi";

    private readonly ITransparencyCallGates _gates;
    private readonly TransparencyJournal _journal;
    private readonly TransparencySnapshotCache _snapshotCache;
    private readonly TransparencyProjector _projector;
    private readonly Action<Exception> _onFailure;
    private readonly TransparencyPublisher _publisher;
    private int _recordingDeliveryFailure;
    private bool _disposed;

    public TransparencyIpcBridge(
        ITransparencyCallGates gates,
        TransparencyJournal journal,
        TransparencySnapshotCache snapshotCache,
        TransparencyProjector projector,
        Action openUi,
        Action<Exception> onFailure)
    {
        ArgumentNullException.ThrowIfNull(projector);
        _gates = gates;
        _journal = journal;
        _snapshotCache = snapshotCache;
        _projector = projector;
        _onFailure = onFailure;
        _publisher = new TransparencyPublisher(HandlePublishFailure);
        _publisher.Published += PublishEvent;

        _gates.RegisterFunction(GetCapabilitiesChannel, GetCapabilities);
        _gates.RegisterFunction(GetSnapshotChannel, GetSnapshot);
        _gates.RegisterPagedFunction(GetEventsChannel, GetEvents);
        _gates.RegisterEvent(EventChannel);
        _gates.RegisterAction(OpenUiChannel, openUi);
        _journal.Recorded += OnRecorded;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _journal.Recorded -= OnRecorded;
        _publisher.Published -= PublishEvent;
        _gates.StopEvent(EventChannel);
        _gates.UnregisterFunction(GetCapabilitiesChannel);
        _gates.UnregisterFunction(GetSnapshotChannel);
        _gates.UnregisterFunction(GetEventsChannel);
        _gates.UnregisterAction(OpenUiChannel);
    }

    private string GetCapabilities() => ProjectSafely(
        () => _projector.ProjectCapabilities(TransparencyCapabilities.Create()));

    private string GetSnapshot() => ProjectSafely(
        () => _projector.ProjectSnapshot(_snapshotCache.Read()));

    private string GetEvents(long afterSequence, int limit) => ProjectSafely(
        () => _projector.ProjectPage(_journal.GetEvents(afterSequence, limit)));

    private void OnRecorded(TransparencyEvent value)
    {
        if (!_disposed)
        {
            _publisher.Publish(value);
        }
    }

    private void PublishEvent(TransparencyEvent value) =>
        _gates.SendEvent(EventChannel, TransparencyJson.Serialize(_projector.ProjectEvent(value)));

    private string ProjectSafely<T>(Func<T> project)
    {
        try
        {
            return TransparencyJson.Serialize(project());
        }
        catch (Exception exception)
        {
            ReportFailure(exception);
            return ProjectionFailureJson;
        }
    }

    private void ReportFailure(Exception exception)
    {
        try
        {
            _onFailure(exception);
        }
        catch
        {
        }
    }

    private void HandlePublishFailure(Exception exception)
    {
        ReportFailure(exception);

        if (Interlocked.Exchange(ref _recordingDeliveryFailure, 1) != 0)
        {
            return;
        }

        try
        {
            _journal.Record(new TransparencyEventDraft(
                "ipc",
                "delivery",
                "publish",
                "error",
                null,
                "Transparency IPC event delivery failed.",
                TransparencyJson.ToElement(new
                {
                    exceptionType = exception.GetType().FullName,
                    exception.Message,
                })));
        }
        finally
        {
            Volatile.Write(ref _recordingDeliveryFailure, 0);
        }
    }
}
