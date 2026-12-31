using Content.Shared._SCM.Performance;
using Content.Shared.GameTicking;
using Robust.Shared.Configuration;
using Robust.Shared.Timing; // SCM
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Content.Server._SCM.Maps;

// SCM-start
/// <summary>
/// Runs MapInit in parent-first order over several ticks. The default budget is
/// <see cref="PerformanceCVars.MapInitBudgetMs"/>. A lone map can opt into a larger slice
/// when the tick has time left. Callers handling a later transfer can keep the map paused.
/// </summary>
// SCM-end
public sealed partial class StagedMapInitSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private Robust.Shared.Profiling.ProfManager _prof = default!; // SCM
    [Dependency] private IGameTiming _timing = default!; // SCM
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private GradualMapDeletionSystem _deletion = default!;

    private readonly Dictionary<EntityUid, PendingMap> _pending = new();
    private readonly List<EntityUid> _maps = new();
    private TimeSpan _budget;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_cfg, PerformanceCVars.MapInitBudgetMs, v => _budget = TimeSpan.FromMilliseconds(v), true);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => _pending.Clear());
    }

    public bool IsPending(EntityUid map)
    {
        return _pending.ContainsKey(map);
    }

    // SCM-start
    internal TimeSpan GridLoadBudget(TimeSpan normal, TimeSpan idleLimit)
        => _pending.Count == 0 ? SliceBudget(normal, idleLimit) : normal;

    // LastTick is the scheduled start, so catch-up ticks already include the backlog.
    // Extend the normal slice only within the first half of a tick. Reserve the rest for replication and other systems.
    private TimeSpan SliceBudget(TimeSpan normal, TimeSpan idleLimit)
    {
        if (idleLimit <= normal || _timing.LastTick == TimeSpan.Zero)
            return normal;

        var remaining = _timing.CalcAdjustedTickPeriod() * 0.5 - (_timing.RealTime - _timing.LastTick);
        return TimeSpan.FromTicks(Math.Clamp(remaining.Ticks, normal.Ticks, idleLimit.Ticks));
    }
    // SCM-end

    public void Queue(EntityUid map, bool unpause = true, TimeSpan idleBudget = default) // SCM
    {
        if (TerminatingOrDeleted(map) || _pending.ContainsKey(map) || _map.IsInitialized(map))
            return;

        if (_budget <= TimeSpan.Zero)
        {
            using (_prof.Group("Map load: immediate MapInit")) // SCM
                _map.InitializeMap(map, unpause); // SCM
            return;
        }

        // SCM-start
        // Staging maps usually have a single grid. Size the queue once, keeping its normal growth steps.
        var root = Transform(map);
        if (root.ChildCount == 1 && root.ChildEnumerator.MoveNext(out var child) &&
            TryComp(child, out TransformComponent? childTransform))
            root = childTransform;

        var pending = new PendingMap { IdleBudget = idleBudget, Unpause = unpause };
        pending.Queue.EnsureCapacity((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)root.ChildCount));
        // SCM-end
        pending.Queue.Enqueue(map);
        _pending.Add(map, pending);
    }

    public override void Update(float frameTime)
    {
        if (_pending.Count == 0)
            return;

        using var profile = _prof.Group("Map load: staged MapInit"); // SCM
        var started = Stopwatch.GetTimestamp();
        _maps.Clear();
        _maps.AddRange(_pending.Keys);

        foreach (var map in _maps)
        {
            var pending = _pending[map];
            if (TerminatingOrDeleted(map) || _deletion.IsDeleting(map))
            {
                _pending.Remove(map);
                continue;
            }

            // SCM-start
            // A ship can use spare tick time only when no other maps are waiting.
            var budget = _maps.Count == 1 ? SliceBudget(_budget, pending.IdleBudget) : _budget;
            // SCM-end

            while (pending.Queue.TryDequeue(out var uid))
            {
                InitOne(uid, pending.Queue);

                // -- Сущности, заспавненные чужим MapInit уже после обхода их родителя, добираем вторым проходом
                if (pending.Queue.Count == 0 && !pending.Sweep)
                {
                    pending.Sweep = true;
                    pending.Queue.Enqueue(map);
                }

                if (Stopwatch.GetElapsedTime(started) >= budget) // SCM
                    break;
            }

            if (pending.Queue.Count == 0)
            {
                _pending.Remove(map);
                if (pending.Unpause && !TerminatingOrDeleted(map)) // SCM
                    _map.SetPaused(map, false);
            }

            if (Stopwatch.GetElapsedTime(started) >= _budget)
                break;
        }
    }

    private void InitOne(EntityUid uid, Queue<EntityUid> queue)
    {
        if (!TryComp(uid, out MetaDataComponent? meta) || meta.EntityLifeStage >= EntityLifeStage.Terminating)
            return;

        var enumerator = Transform(uid).ChildEnumerator;
        while (enumerator.MoveNext(out var child))
        {
            queue.Enqueue(child);
        }

        if (meta.EntityLifeStage < EntityLifeStage.MapInitialized)
            EntityManager.RunMapInit(uid, meta);
    }

    private sealed class PendingMap
    {
        public bool Unpause; // SCM
        public TimeSpan IdleBudget; // SCM
        public readonly Queue<EntityUid> Queue = new();
        public bool Sweep;
    }
}
