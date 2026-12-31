namespace Content.Shared.Interaction.Events;

// SCM-start
public sealed class ChangeDirectionAttemptEvent : EntityEventArgs, ICancellableEvent
{
    public bool Cancelled { get; set; }
    public void Cancel() => Cancelled = true;
    public void Uncancel() => Cancelled = false;
    // SCM-end

    public ChangeDirectionAttemptEvent(EntityUid uid)
    {
        Uid = uid;
    }

    public EntityUid Uid { get; }
}
