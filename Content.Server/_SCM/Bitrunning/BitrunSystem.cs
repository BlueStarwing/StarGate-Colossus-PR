using Content.Server._SCM.Maps;
using Content.Server.GameTicking;
using Content.Server.Mind;
using Content.Server.Power.EntitySystems;
using Content.Shared._SCM.Bitrunning;
using Content.Shared.GameTicking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Power;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._SCM.Bitrunning;

public sealed partial class BitrunSystem : EntitySystem
{
    [Dependency] private IGameTiming _clock = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private GradualMapDeletionSystem _deletion = default!;

    private const int Capacity = 4;
    private const string Slot = "bitrun-body";
    private const BitrunUiKey Key = BitrunUiKey.Key;
    private readonly HashSet<EntityUid> _open = new();
    private Guid _generation = Guid.NewGuid();
    private Run? _run;

    private sealed class Run(EntityUid console, Guid id, TimeSpan deadline)
    {
        public readonly EntityUid Console = console;
        public readonly Guid Id = id;
        public BitrunPhase Phase = BitrunPhase.Recruiting;
        public TimeSpan Deadline = deadline;
        public TimeSpan CheckAt;
        public EntityUid Map;
        public EntityUid Grid;
        public EntityUid Receiver;
        public EntityUid Module;
        public EntityCoordinates ModuleSpawn;
        public readonly List<EntityCoordinates> Spawns = new(Capacity);
        public readonly List<Link> Players = new(Capacity);
        public readonly HashSet<NetUserId> Roster = new();
        public IEnumerator<bool>? Builder;
        public int Connections;
        public bool Started => Connections != 0;
        public bool Pending;
    }

    private sealed class Link(EntityUid body, EntityUid mind, EntityUid pod, NetUserId user)
    {
        public readonly EntityUid Body = body;
        public readonly EntityUid Mind = mind;
        public readonly EntityUid Pod = pod;
        public readonly NetUserId User = user;
        public EntityUid? Avatar;
        public bool Connected;
    }

    public override void Initialize()
    {
        base.Initialize();
        InitializeLinks();
        RegisterDevice<BitrunConsoleComponent>();
        RegisterDevice<BitrunPodComponent>();
        SubscribeLocalEvent<BitrunReceiverComponent, InteractUsingEvent>(OnDelivery);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(args =>
        {
            if (args.New == GameRunLevel.PostRound && _run is { } run)
                Finish(run);
        });
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _open.Clear();
            _movedVirtuals.Clear();
            if (_run is { } run)
                Finish(run);
            _run = null;
            _generation = Guid.NewGuid();
        });
    }

    private void RegisterDevice<T>() where T : Component
    {
        Subs.BuiEvents<T>(Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>((Entity<T> ent, ref BoundUIOpenedEvent _) =>
            {
                _open.Add(ent.Owner);
                Refresh(ent.Owner);
            });
            subs.Event<BoundUIClosedEvent>((Entity<T> ent, ref BoundUIClosedEvent _) =>
            {
                if (!_ui.IsUiOpen(ent.Owner, Key))
                    _open.Remove(ent.Owner);
            });
            subs.Event<BitrunRequest>((Entity<T> ent, ref BitrunRequest msg) => Request(ent.Owner, msg));
        });
        SubscribeLocalEvent<T, PowerChangedEvent>((Entity<T> ent, ref PowerChangedEvent ev) =>
            DeviceChanged(ent.Owner, ev.Powered));
        SubscribeLocalEvent<T, AnchorStateChangedEvent>((Entity<T> ent, ref AnchorStateChangedEvent ev) =>
            DeviceChanged(ent.Owner, ev.Anchored));
        SubscribeLocalEvent<T, EntityTerminatingEvent>((Entity<T> ent, ref EntityTerminatingEvent _) =>
        {
            _open.Remove(ent.Owner);
            DeviceChanged(ent.Owner, false);
        }, before: [typeof(MindSystem)]);
    }

    private void DeviceChanged(EntityUid uid, bool available)
    {
        if (!available && _run is { } run)
        {
            if (run.Console == uid)
                Finish(run);
            else
                Disconnect(uid);
        }

        if (_open.Contains(uid))
            Refresh(uid);
    }

    private bool Online(EntityUid device) =>
        !TerminatingOrDeleted(device) && Transform(device).Anchored &&
        Transform(device).GridUid != null && this.IsPowered(device, EntityManager);

    private bool Linked(EntityUid pod, Run run) =>
        Online(pod) && Online(run.Console) &&
        Transform(pod).GridUid == Transform(run.Console).GridUid &&
        _transform.InRange(Transform(pod).Coordinates, Transform(run.Console).Coordinates, 5f);

    private void RefreshAll()
    {
        foreach (var uid in _open)
            Refresh(uid);
    }

    private void Refresh(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return;

        var pod = HasComp<BitrunPodComponent>(uid);
        var run = _run;
        var phase = run?.Phase ?? BitrunPhase.Idle;
        if (!Online(uid))
            phase = BitrunPhase.Offline;
        else if (run is { Phase: not BitrunPhase.Recovering } && (pod ? !Linked(uid, run) : uid != run.Console))
            phase = BitrunPhase.Busy;

        var canAct = pod
            ? run != null && phase is BitrunPhase.Recruiting or BitrunPhase.Preparing or BitrunPhase.Running &&
              run.Roster.Count < Capacity && _containers.GetContainer(uid, Slot).Count == 0
            : phase == BitrunPhase.Idle;
        _ui.SetUiState(uid, Key, new BitrunState(phase, pod, run?.Roster.Count ?? 0,
            run?.Deadline ?? TimeSpan.Zero, run?.Id ?? _generation, canAct));
    }

    private void Request(EntityUid uid, BitrunRequest msg)
    {
        var user = msg.Actor;
        if (_ticker.RunLevel == GameRunLevel.PostRound || !_ui.IsUiOpen(uid, Key, user) ||
            !Online(uid) || !HasComp<ActorComponent>(user) || !_mobs.IsAlive(user) ||
            HasComp<BitrunAvatarComponent>(user) || _containers.IsEntityInContainer(user) ||
            !_interaction.InRangeUnobstructed(user, uid))
            return;

        if (HasComp<BitrunConsoleComponent>(uid))
        {
            if (_run != null || msg.Session != _generation)
                return;

            _run = new Run(uid, Guid.NewGuid(), _clock.CurTime + TimeSpan.FromMinutes(1));
            RefreshAll();
            return;
        }

        if (_run is not { Phase: not BitrunPhase.Recovering } run || run.Id != msg.Session ||
            _clock.CurTime >= run.Deadline || !Linked(uid, run) || !TrySeat(run, uid, user))
            return;

        run.Pending = true;
        _ui.CloseUi(uid, Key, user);
        if (run.Phase == BitrunPhase.Recruiting)
        {
            run.Phase = BitrunPhase.Preparing;
            run.Deadline = _clock.CurTime + TimeSpan.FromSeconds(30);
            run.Builder = BuildArena(run).GetEnumerator();
        }

        RefreshAll();
    }

    public override void Update(float frameTime)
    {
        if (_movedVirtuals.Count != 0)
            CheckMovedVirtuals();

        if (_run is not { } run)
            return;

        var now = _clock.CurTime;
        if (run.Phase == BitrunPhase.Recovering)
        {
            if (now >= run.Deadline && (!run.Map.IsValid() || !Exists(run.Map)))
            {
                _run = null;
                _generation = Guid.NewGuid();
                RefreshAll();
            }
            return;
        }

        if (now >= run.Deadline)
        {
            Finish(run);
            return;
        }

        if (now >= run.CheckAt)
        {
            run.CheckAt = now + TimeSpan.FromMilliseconds(250);
            if (!Online(run.Console))
            {
                Finish(run);
                return;
            }

            if (run.Phase == BitrunPhase.Recruiting)
                return;

            for (var i = run.Players.Count - 1; i >= 0; i--)
            {
                var link = run.Players[i];
                if (!Valid(run, link))
                    Leave(run, link);
            }

            if (run.Phase == BitrunPhase.Recovering)
                return;

            if (run.Players.Count == 0 || run.Started && (TerminatingOrDeleted(run.Map) || TerminatingOrDeleted(run.Grid) ||
                TerminatingOrDeleted(run.Receiver) || TerminatingOrDeleted(run.Module) ||
                Transform(run.Module).MapUid != run.Map))
            {
                Finish(run);
                return;
            }

            if (run.Started)
                RecoverArenaModule(run);
        }

        if (!run.Pending)
            return;

        try
        {
            if (run.Builder is { } builder)
            {
                if (builder.MoveNext())
                    return;

                builder.Dispose();
                run.Builder = null;
                if (TerminatingOrDeleted(run.Map) || _deletion.IsDeleting(run.Map) || _arenaMaps.IsPaused(run.Map))
                {
                    Finish(run);
                    return;
                }

                if (run.Spawns.Count != Capacity || !HasComp<BitrunModuleComponent>(run.Module) ||
                    !HasComp<BitrunReceiverComponent>(run.Receiver))
                    throw new InvalidOperationException("Incomplete archive arena.");

                MarkVirtual(run.Module, run.Map);
                MarkVirtual(run.Receiver, run.Map);
            }

            // Keep body creation and the equipment/control handover on separate ticks.
            foreach (var player in run.Players)
            {
                if (player.Connected)
                    continue;

                if (!Valid(run, player))
                    Leave(run, player);
                else if (player.Avatar is { } avatar)
                    Connect(run, player, avatar);
                else
                    PrepareAvatar(run, player);
                return;
            }

            run.Pending = false;
            if (run.Phase == BitrunPhase.Preparing && run.Players.Count > 0)
            {
                run.Phase = BitrunPhase.Running;
                run.Deadline = now + Comp<BitrunConsoleComponent>(run.Console).Duration;
                RefreshAll();
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Bitrun {run.Id} aborted during preparation: {ex}");
            Finish(run);
        }
    }

    private void OnDelivery(EntityUid uid, BitrunReceiverComponent component, InteractUsingEvent args)
    {
        if (args.Handled || _run is not { Phase: BitrunPhase.Running } run ||
            run.Receiver != uid || run.Module != args.Used || _clock.CurTime >= run.Deadline ||
            Transform(uid).MapUid != run.Map || Transform(args.User).MapUid != run.Map ||
            !_hands.IsHolding(args.User, args.Used) || !_interaction.InRangeUnobstructed(args.User, uid))
            return;

        foreach (var link in run.Players)
        {
            if (link.Avatar != args.User || !Valid(run, link))
                continue;

            args.Handled = true;
            Finish(run, true);
            return;
        }
    }

    private void Finish(Run run, bool success = false)
    {
        if (run != _run || run.Phase == BitrunPhase.Recovering)
            return;

        // Closing the session first makes nested removal and delivery events harmless.
        run.Phase = BitrunPhase.Recovering;
        var console = CompOrNull<BitrunConsoleComponent>(run.Console);
        // Once map creation starts, even an interrupted start must respect the restart limit.
        run.Deadline = _clock.CurTime + (run.Map.IsValid() ? console?.Recovery ?? TimeSpan.FromMinutes(1) : TimeSpan.Zero);
        run.Builder?.Dispose();
        run.Builder = null;
        while (run.Players.Count > 0)
            Leave(run, run.Players[^1], success);

        if (run.Map.IsValid() && !TerminatingOrDeleted(run.Map))
            _deletion.QueueDelete(run.Map, TimeSpan.FromMilliseconds(2), deferUntilNextTick: true);

        if (success && console != null && Online(run.Console))
            SpawnAttachedTo(console.Reward, Transform(run.Console).Coordinates); // SCM

        RefreshAll();
    }
}
