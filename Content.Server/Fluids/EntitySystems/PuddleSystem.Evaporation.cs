using Content.Server._SCM.Fluids; // SCM
using Content.Shared._SCM.Fluids; // SCM
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;
using Robust.Shared.Prototypes; // SCM
using Robust.Shared.Utility; // SCM

namespace Content.Server.Fluids.EntitySystems;

public sealed partial class PuddleSystem
{
    private static readonly TimeSpan EvaporationCooldown = TimeSpan.FromSeconds(1);

    // SCM-start
    private readonly PuddleSchedule _schedule = new();

    private void InitializeEvaporation()
    {
        SubscribeLocalEvent<PuddleComponent, ComponentStartup>(OnPuddleStartup);
        SubscribeLocalEvent<PuddleComponent, MapInitEvent>(OnPuddleMapInit);
        SubscribeLocalEvent<PuddleComponent, ComponentShutdown>(OnPuddleShutdown);
        SubscribeLocalEvent<PuddleComponent, EntityPausedEvent>(OnPuddlePaused);
        SubscribeLocalEvent<PuddleComponent, EntityUnpausedEvent>(OnPuddleUnpaused);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPuddleReagentsReloaded);
    }

    private void OnPuddleStartup(Entity<PuddleComponent> ent, ref ComponentStartup args)
    {
        // Restored grids can skip MapInit. A saved deadline of zero is valid.
        if (_map.IsInitialized(Transform(ent).MapUid) ||
            TryComp<PuddleDryingComponent>(ent, out var drying) && drying.DryingStart != null)
            RefreshPuddle(ent);
    }

    private void OnPuddleMapInit(Entity<PuddleComponent> ent, ref MapInitEvent args)
    {
        RefreshPuddle(ent);
    }

    private void OnPuddlePaused(Entity<PuddleComponent> ent, ref EntityPausedEvent args)
    {
        _schedule.Remove(ent);
    }

    private void OnPuddleUnpaused(Entity<PuddleComponent> ent, ref EntityUnpausedEvent args)
    {
        if (TryComp<EvaporationComponent>(ent, out var evaporation))
            evaporation.NextTick += args.PausedTime;

        if (TryComp<PuddleDryingComponent>(ent, out var drying) && drying.DryingStart != null)
        {
            drying.DryingStart += args.PausedTime;
            drying.NextDrying += args.PausedTime;
            Dirty(ent, drying);
        }

        if (LifeStage(ent) == EntityLifeStage.MapInitialized)
            RefreshPuddle(ent);
    }

    private void OnPuddleShutdown(Entity<PuddleComponent> ent, ref ComponentShutdown args)
    {
        _schedule.Remove(ent);
    }

    private void OnPuddleReagentsReloaded(PrototypesReloadedEventArgs args)
    {
        if (!args.ByType.TryGetValue(typeof(ReagentPrototype), out var reagents))
            return;

        var query = EntityQueryEnumerator<PuddleComponent>();
        while (query.MoveNext(out var uid, out var puddle))
        {
            if (puddle.Solution is not { } solution)
                continue;

            foreach (var (id, _) in solution.Comp.Solution.Contents)
            {
                if (!reagents.Modified.ContainsKey(id.Prototype))
                    continue;

                UpdateEvaporation(uid, solution.Comp.Solution);
                break;
            }
        }
    }

    private void RefreshPuddle(Entity<PuddleComponent> ent)
    {
        if (TryComp<PuddleDryingComponent>(ent, out var drying))
        {
            if (drying.DryingStart == null)
            {
                drying.DryingStart = PuddleTime(ent) + drying.Delay;
                Dirty(ent, drying);
            }

            drying.NextDrying ??= drying.DryingStart;
        }

        if (_solutionContainerSystem.ResolveSolution(ent.Owner, ent.Comp.SolutionName, ref ent.Comp.Solution, out var solution))
            UpdateEvaporation(ent, solution);
    }

    private void UpdateEvaporation(EntityUid uid, Solution solution)
    {
        var drying = CompOrNull<PuddleDryingComponent>(uid);
        if (LifeStage(uid) < EntityLifeStage.MapInitialized && drying?.DryingStart == null &&
            !_map.IsInitialized(Transform(uid).MapUid))
            return;

        var (water, residue) = ClassifyPuddle(solution);
        TimeSpan? nextWater = null;
        if (water)
        {
            var evaporation = EnsureComp<EvaporationComponent>(uid);
            if (evaporation.EvaporationAmount > FixedPoint2.Zero)
            {
                evaporation.NextTick ??= PuddleTime(uid) + EvaporationCooldown;
                nextWater = evaporation.NextTick;
            }
            else
                evaporation.NextTick = null;
        }
        else if (TryComp<EvaporationComponent>(uid, out var inactive))
        {
            // Keep a configured multiplier even while the puddle contains no water.
            if (inactive.EvaporationAmount == FixedPoint2.New(1))
                RemComp<EvaporationComponent>(uid);
            else
                inactive.NextTick = null;
        }

        if (IsPaused(uid) || EntityManager.IsQueuedForDeletion(uid))
            return;

        var nextResidue = residue && drying != null && drying.Speed > FixedPoint2.Zero ? drying.NextDrying : null;
        _schedule.Set(uid, nextWater, nextResidue);
    }

    private void TickEvaporation()
    {
        var now = _timing.CurTime;
        var budget = _schedule.Budget(now, _timing.TickRate);
        while (budget-- > 0 && _schedule.TryTake(now, out var uid, out var times))
        {
            if (EntityManager.IsQueuedForDeletion(uid) || !_puddleQuery.TryGetComponent(uid, out var puddle) ||
                !_solutionContainerSystem.ResolveSolution(uid, puddle.SolutionName, ref puddle.Solution, out var solution))
                continue;

            // Advance deadlines before UpdateChemicals can cause a refill or a reaction.
            var water = FixedPoint2.Zero;
            var residue = FixedPoint2.Zero;
            if (times.Water is { } wet && wet <= now && TryComp<EvaporationComponent>(uid, out var evaporation))
            {
                water = evaporation.EvaporationAmount;
                evaporation.NextTick = NextDose(wet, now);
            }

            if (times.Residue is { } dry && dry <= now && TryComp<PuddleDryingComponent>(uid, out var drying))
            {
                residue = drying.Speed;
                drying.NextDrying = NextDose(dry, now);
            }

            var before = solution.Volume;
            RemoveDose(solution, water, residue);
            if (solution.Volume == before)
            {
                UpdateEvaporation(uid, solution);
                continue;
            }

            if (solution.Volume == FixedPoint2.Zero)
            {
                SpawnAttachedTo("PuddleSparkle", Transform(uid).Coordinates);
                QueueDel(uid);
            }

            // An empty solution still needs its change event, but has no reaction candidates.
            _solutionContainerSystem.UpdateChemicals(puddle.Solution.Value, needsReactionsProcessing: solution.Contents.Count != 0);
        }
    }

    private TimeSpan NextDose(TimeSpan due, TimeSpan now)
    {
        // Keep sub-tick precision at 30 Hz, but never replay a backlog in consecutive ticks.
        var lateTicks = (now - due).Ticks / _timing.TickPeriod.Ticks;
        return due + _timing.TickPeriod * lateTicks + EvaporationCooldown;
    }

    private void RemoveDose(Solution solution, FixedPoint2 water, FixedPoint2 residue)
    {
        FixedPoint2 Dose(ReagentPrototype prototype) =>
            prototype.EvaporationSpeed > FixedPoint2.Zero ? water * prototype.EvaporationSpeed : residue;

        var contents = solution.Contents;
        if (contents.Count == 1)
        {
            solution.RemoveSolution(Dose(_prototypeManager.Index<ReagentPrototype>(contents[0].Reagent.Prototype)));
            return;
        }

        if (contents.Count == 2 && contents[0].Reagent.Prototype != contents[1].Reagent.Prototype)
        {
            for (var i = 1; i >= 0; i--)
            {
                var id = contents[i].Reagent;
                // These prototypes are distinct. Matching the DNA again allocates two set differences.
                solution.RemoveReagent(id, Dose(_prototypeManager.Index<ReagentPrototype>(id.Prototype)),
                    ignoreReagentData: true);
            }
            return;
        }

        var prototypes = solution.GetReagentPrototypes(_prototypeManager);
        if (prototypes.Count == 1)
        {
            // Different samples of a single reagent share one proportional dose.
            solution.RemoveSolution(Dose(_prototypeManager.Index<ReagentPrototype>(contents[0].Reagent.Prototype)));
            return;
        }

        // Match SplitSolutionWithOnly's swap order and rounding without removing and re-adding
        // every excluded sample through chemistry for each prototype. Order breaks ties on footsteps.
        var remaining = new List<ReagentQuantity>(contents);
        var excluded = new List<ReagentQuantity>(contents.Count);
        Solution? samples = null;
        foreach (var (prototype, total) in prototypes)
        {
            var amount = Dose(prototype);
            if (amount <= FixedPoint2.Zero)
                continue;

            excluded.Clear();
            for (var i = remaining.Count - 1; i >= 0; i--)
            {
                if (remaining[i].Reagent.Prototype != prototype.ID)
                    excluded.Add(remaining.RemoveSwap(i));
            }

            if (amount >= total)
                remaining.Clear();
            else if (remaining.Count == 1)
                remaining[0] = new ReagentQuantity(remaining[0].Reagent, total - amount);
            else
            {
                // All DNA variants share a single proportional dose.
                samples ??= new Solution();
                samples.SetContents(remaining);
                samples.RemoveSolution(amount);
                remaining.Clear();
                remaining.AddRange(samples.Contents);
            }

            remaining.AddRange(excluded);
        }

        solution.SetContents(remaining);
    }
    // SCM-end
}
