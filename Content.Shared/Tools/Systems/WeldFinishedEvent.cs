using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared.Tools.Systems;

/// <summary>
///     Raised after welding do_after has finished. It doesn't guarantee success,
///     use <see cref="WeldableChangedEvent"/> to get updated status.
/// </summary>
[Serializable, NetSerializable]
// SCM-start
public sealed partial class WeldFinishedEvent : DoAfterEvent
{
    [DataField] public bool Welded;

    public override DoAfterEvent Clone() => new WeldFinishedEvent { Welded = Welded };
}
// SCM-end
