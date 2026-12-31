namespace Content.Shared.Emoting
{
    // SCM-start
    public sealed class EmoteAttemptEvent : EntityEventArgs, ICancellableEvent
    {
        public bool Cancelled { get; set; }
        public void Cancel() => Cancelled = true;
        public void Uncancel() => Cancelled = false;
        // SCM-end

        public EmoteAttemptEvent(EntityUid uid)
        {
            Uid = uid;
        }

        public EntityUid Uid { get; }
    }
}
