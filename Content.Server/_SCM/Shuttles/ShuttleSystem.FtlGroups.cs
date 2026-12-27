using System.Linq;
using Content.Server._SCM.Shuttles;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;

namespace Content.Server.Shuttles.Systems;

public sealed partial class ShuttleSystem
{
    [Dependency] private DockIndexSystem _flightDocks = default!;

    // Reuse the departure set. An in-flight lock change cannot strand a passenger
    // or add an unrelated shuttle to a flight already under way.
    private readonly Dictionary<EntityUid, HashSet<EntityUid>> _flightGroups = new();
    private readonly HashSet<EntityUid> _changedFlights = new();

    // A chain can contain edges between two followers. Restore each pair once,
    // after all endpoints have moved, without scanning the grid's child entities.
    private void RedockFlight(HashSet<EntityUid> group)
    {
        if (group.Count < 2)
            return;

        foreach (var grid in group)
        {
            if (_flightDocks.DocksOn(grid) is not { } ports)
                continue;

            foreach (var port in ports)
            {
                if (!TryComp<DockingComponent>(port, out var dock) ||
                    dock.DockedWith is not { } other || port.CompareTo(other) >= 0 ||
                    !TryComp<DockingComponent>(other, out var peer) || peer.DockedWith != port ||
                    Transform(other).GridUid is not { } neighbor || !group.Contains(neighbor))
                    continue;

                _dockSystem.Dock((port, dock), (other, peer), noEvent: true);
            }
        }
    }

    private void OnFlightUndock(UndockEvent ev)
    {
        if (_flightGroups.Count == 0)
            return;

        InvalidateFlight(ev.GridAUid);
        InvalidateFlight(ev.GridBUid);
    }

    private void InvalidateFlight(EntityUid grid)
    {
        if (TryComp<FTLComponent>(grid, out var flight))
            InvalidateFlight(grid, flight);
    }

    private void InvalidateFlight(EntityUid grid, FTLComponent flight)
    {
        var leader = flight.LinkedShuttle ?? grid;
        if (_flightGroups.ContainsKey(leader))
            _changedFlights.Add(leader);
    }

    // Several ports can disappear in a single tick. Repartition only the affected
    // flights, once the docking system has finished removing those connections.
    private void UpdateFlightGroups()
    {
        if (_changedFlights.Count == 0)
            return;

        foreach (var leader in _changedFlights)
        {
            if (!_flightGroups.Remove(leader, out var remaining))
                continue;

            remaining.RemoveWhere(grid => TerminatingOrDeleted(grid) ||
                !HasComp<ShuttleComponent>(grid) ||
                !TryComp<FTLComponent>(grid, out var ftl) ||
                ftl.State is not (FTLState.Travelling or FTLState.Arriving) ||
                (ftl.LinkedShuttle ?? grid) != leader);

            // Keep the original leader on its side of the split. Other connected
            // components finish independently using the route saved at departure.
            var stack = new Stack<EntityUid>();
            while (remaining.Count > 0)
            {
                var root = remaining.Contains(leader) ? leader : remaining.First();
                var connected = new HashSet<EntityUid> { root };
                remaining.Remove(root);
                stack.Push(root);
                while (stack.TryPop(out var grid))
                {
                    var flight = Comp<FTLComponent>(grid);
                    flight.LinkedShuttle = grid == root ? null : root;
                    if (_flightDocks.DocksOn(grid) is not { } ports)
                        continue;

                    foreach (var port in ports)
                    {
                        if (!TryComp<DockingComponent>(port, out var dock) ||
                            dock.DockedWith is not { } other ||
                            !_xformQuery.TryComp(other, out var transform) ||
                            transform.GridUid is not { } neighbor ||
                            !remaining.Remove(neighbor))
                            continue;

                        connected.Add(neighbor);
                        stack.Push(neighbor);
                    }
                }

                if (connected.Count > 1)
                    _flightGroups.Add(root, connected);
            }
        }

        _changedFlights.Clear();
    }
}
