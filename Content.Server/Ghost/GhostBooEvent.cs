namespace Content.Server.Ghost
{
    public sealed class GhostBooEvent : EntityEventArgs, IHandleableEvent // SCM
    {
        public bool Handled { get; set; } // SCM
    }
}
