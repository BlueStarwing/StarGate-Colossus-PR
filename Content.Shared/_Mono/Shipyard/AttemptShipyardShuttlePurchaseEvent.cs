using Content.Shared._NF.Shipyard.Prototypes;

namespace Content.Shared._Mono.Shipyard;

// SCM-start: check purchase limits before loading a grid.
[ByRefEvent]
public sealed class AttemptShipyardShuttlePurchaseEvent(EntityUid purchaser, VesselPrototype vessel, LocId? cancelReason = null) : EntityEventArgs, ICancellableEvent
{
    public bool Cancelled { get; set; }
    public void Cancel() => Cancelled = true;
    public void Uncancel() => Cancelled = false;
    // SCM-end
    public EntityUid Purchaser { get; } = purchaser;
    public VesselPrototype Vessel { get; } = vessel;
    public LocId CancelReason { get; set;  } = cancelReason ?? "shipyard-console-denied";
}
