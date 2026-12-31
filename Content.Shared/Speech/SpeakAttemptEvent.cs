namespace Content.Shared.Speech
{
    // SCM-start
    public sealed class SpeakAttemptEvent : EntityEventArgs, ICancellableEvent
    {
        public bool Cancelled { get; set; }
        public void Cancel() => Cancelled = true;
        public void Uncancel() => Cancelled = false;
        // SCM-end

        public SpeakAttemptEvent(EntityUid uid)
        {
            Uid = uid;
        }

        public EntityUid Uid { get; }
    }
}
