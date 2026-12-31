namespace Content.Shared.Interaction.Events
{
    // SCM-start
    public sealed class UseAttemptEvent(EntityUid uid, EntityUid used) : EntityEventArgs, ICancellableEvent
    {
        public bool Cancelled { get; set; }
        public void Cancel() => Cancelled = true;
        public void Uncancel() => Cancelled = false;
        // SCM-end

        public EntityUid Uid { get; } = uid;

        public EntityUid Used = used;
    }
}
