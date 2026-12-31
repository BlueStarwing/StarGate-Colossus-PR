namespace Content.Shared.Pulling.Events
{
    /// <summary>
    ///     Directed event raised on the puller to see if it can start pulling something.
    /// </summary>
    // SCM-start
    public sealed class StartPullAttemptEvent : EntityEventArgs, ICancellableEvent
    {
        public bool Cancelled { get; set; }
        public void Cancel() => Cancelled = true;
        public void Uncancel() => Cancelled = false;
        // SCM-end

        public StartPullAttemptEvent(EntityUid puller, EntityUid pulled)
        {
            Puller = puller;
            Pulled = pulled;
        }

        public EntityUid Puller { get; }
        public EntityUid Pulled { get; }
    }
}
