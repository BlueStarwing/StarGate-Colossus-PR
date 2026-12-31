namespace Content.Shared.Pulling.Events
{
    /// <summary>
    ///     Directed event raised on the pulled to see if it can be pulled.
    /// </summary>
    // SCM-start
    public sealed class BeingPulledAttemptEvent : EntityEventArgs, ICancellableEvent
    {
        public bool Cancelled { get; set; }
        public void Cancel() => Cancelled = true;
        public void Uncancel() => Cancelled = false;
        // SCM-end

        public BeingPulledAttemptEvent(EntityUid puller, EntityUid pulled)
        {
            Puller = puller;
            Pulled = pulled;
        }

        public EntityUid Puller { get; }
        public EntityUid Pulled { get; }
    }
}
