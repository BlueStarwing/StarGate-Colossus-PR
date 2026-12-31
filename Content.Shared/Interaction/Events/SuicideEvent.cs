using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.Interaction.Events;

/// <summary>
///     Raised Directed at an entity to check whether they will handle the suicide.
/// </summary>
// SCM-start
public sealed class SuicideEvent : EntityEventArgs, IHandleableEvent
{
    public bool Handled { get; set; }
    // SCM-end

    public SuicideEvent(EntityUid victim)
    {
        Victim = victim;
    }

    public DamageSpecifier? DamageSpecifier;
    public ProtoId<DamageTypePrototype>? DamageType;
    public EntityUid Victim { get; private set; }
}

// SCM-start
public sealed class SuicideByEnvironmentEvent : EntityEventArgs, IHandleableEvent
{
    public bool Handled { get; set; }
    // SCM-end

    public SuicideByEnvironmentEvent(EntityUid victim)
    {
        Victim = victim;
    }

    public EntityUid Victim { get; set; }
}

// SCM-start
public sealed class SuicideGhostEvent : EntityEventArgs, IHandleableEvent
{
    public bool Handled { get; set; }
    // SCM-end

    public SuicideGhostEvent(EntityUid victim)
    {
        Victim = victim;
    }

    public EntityUid Victim { get; set; }
    public bool CanReturnToBody;
}
