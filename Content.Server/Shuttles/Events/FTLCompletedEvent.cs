using Content.Server.Shuttles.Systems;

namespace Content.Server.Shuttles.Events;

/// <summary>
/// Raised when <see cref="ShuttleSystem.FasterThanLight"/> has completed FTL Travel.
/// </summary>
[ByRefEvent]
// SCM-start
public readonly record struct FTLCompletedEvent(EntityUid Entity, EntityUid MapUid)
{
    // Only the grids that made this jump. The destination station can already be docked.
    internal IReadOnlySet<EntityUid>? FlightGroup { get; init; }
}
// SCM-end
