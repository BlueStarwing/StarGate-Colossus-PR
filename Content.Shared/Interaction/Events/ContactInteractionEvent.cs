namespace Content.Shared.Interaction.Events;

/// <summary>
///     Raised directed at two entities to indicate that they came into contact, usually as a result of some other interaction.
/// </summary>
/// <remarks>
///     This is currently used by the forensics and disease systems to perform on-contact interactions.
/// </remarks>
// SCM-start
public sealed class ContactInteractionEvent : EntityEventArgs, IHandleableEvent
{
    public bool Handled { get; set; }
    // SCM-end

    public EntityUid Other;

    public ContactInteractionEvent(EntityUid other)
    {
        Other = other;
    }
}
