namespace Content.Shared.DeviceLinking.Events;

// SCM-start
public sealed class LinkAttemptEvent : EntityEventArgs, ICancellableEvent
{
    public bool Cancelled { get; set; }
    public void Cancel() => Cancelled = true;
    public void Uncancel() => Cancelled = false;
    // SCM-end

    public readonly EntityUid Source;
    public readonly EntityUid Sink;
    public readonly EntityUid? User;
    public readonly string SourcePort;
    public readonly string SinkPort;

    public LinkAttemptEvent(EntityUid? user, EntityUid source, string sourcePort, EntityUid sink, string sinkPort)
    {
        User = user;
        Source = source;
        SourcePort = sourcePort;
        Sink = sink;
        SinkPort = sinkPort;
    }
}
