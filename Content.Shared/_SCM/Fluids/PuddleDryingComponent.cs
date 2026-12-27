using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._SCM.Fluids;

/// <summary>
/// Makes the reagents of a puddle that don't evaporate on their own (everything but water and the like)
/// dry out once <see cref="Delay"/> has passed since the puddle appeared. Water keeps evaporating as before.
/// </summary>
[RegisterComponent, NetworkedComponent]
[AutoGenerateComponentState] // SCM
public sealed partial class PuddleDryingComponent : Component
{
    /// <summary>
    /// How long after the puddle appeared it starts to dry out.
    /// </summary>
    [DataField]
    public TimeSpan Delay = TimeSpan.FromMinutes(2);

    /// <summary>
    /// How many units of each reagent dry out per second, the same as water evaporates.
    /// </summary>
    [DataField, AutoNetworkedField] // SCM
    public FixedPoint2 Speed = FixedPoint2.New(0.3);

    /// <summary>
    /// When the puddle starts to dry out, set when it appears.
    /// </summary>
    // SCM-start
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField]
    public TimeSpan? DryingStart;

    // Server-only. Keep the next dose through a refill or a grid save.
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan? NextDrying;
    // SCM-end
}
