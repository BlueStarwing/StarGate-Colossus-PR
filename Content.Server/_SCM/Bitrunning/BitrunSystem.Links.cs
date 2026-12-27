using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Server.Station.Systems;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared._SCM.Bitrunning;
using Content.Shared.Actions;
using Content.Shared.Body.Events;
using Content.Shared.Hands.Components;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Server._SCM.Bitrunning;

public sealed partial class BitrunSystem
{
    [Dependency] private MindSystem _minds = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private StationSpawningSystem _spawning = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private MetaDataSystem _meta = default!;

    private readonly Queue<EntityUid> _movedVirtuals = new();

    private void InitializeLinks()
    {
        _players.PlayerStatusChanged += OnPlayerStatus;
        SubscribeLocalEvent<BitrunPodComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<BitrunPodComponent, GetVerbsEvent<AlternativeVerb>>(OnEjectVerb);
        SubscribeLocalEvent<BitrunBodyComponent, EntityTerminatingEvent>(OnBodyDeleted, before: [typeof(MindSystem)]);
        SubscribeLocalEvent<BitrunAvatarComponent, EntityTerminatingEvent>(OnAvatarDeleted, before: [typeof(MindSystem)]);
        SubscribeLocalEvent<BitrunBodyComponent, MobStateChangedEvent>(OnBodyState);
        SubscribeLocalEvent<BitrunAvatarComponent, MobStateChangedEvent>(OnAvatarState);
        SubscribeLocalEvent<BitrunAvatarComponent, MindUnvisitedMessage>((uid, _, _) => Disconnect(uid));
        SubscribeLocalEvent<BitrunAvatarComponent, BitrunDisconnectEvent>(OnDisconnectAction);
        SubscribeLocalEvent<BitrunVirtualComponent, MapUidChangedEvent>(OnVirtualMoved);
        SubscribeLocalEvent<BitrunVirtualComponent, OrganRemovedFromBodyEvent>(OnOrganRemoved,
            before: [typeof(BrainSystem)]);
        SubscribeLocalEvent<GhostAttemptHandleEvent>(OnGhostAttempt);
    }

    public override void Shutdown()
    {
        _players.PlayerStatusChanged -= OnPlayerStatus;
        _run?.Builder?.Dispose();
        base.Shutdown();
    }

    private bool TrySeat(Run run, EntityUid pod, EntityUid body)
    {
        if (run.Roster.Count >= Capacity || HasComp<BitrunBodyComponent>(body) || !HasComp<HandsComponent>(body) ||
            !_minds.TryGetMind(body, out var mindId, out var mind) || mind.OwnedEntity != body ||
            mind.IsVisitingEntity || mind.UserId is not { } user ||
            Comp<ActorComponent>(body).PlayerSession.UserId != user)
            return false;

        if (run.Roster.Contains(user))
        {
            _popup.PopupEntity(Loc.GetString("scm-bitrun-already-played"), body, body);
            return false;
        }

        var slot = _containers.GetContainer(pod, Slot);
        if (slot.Count != 0 || !_containers.Insert(body, slot))
            return false;

        run.Players.Add(new Link(body, mindId, pod, user));
        run.Roster.Add(user);
        EnsureComp<BitrunBodyComponent>(body);
        SetOccupied(pod, true);
        return true;
    }

    private void SetOccupied(EntityUid pod, bool occupied)
    {
        if (TryComp<ShipyardSellConditionComponent>(pod, out var sale))
            sale.BlockSale = occupied;

        if (!TerminatingOrDeleted(pod))
            _appearance.SetData(pod, BitrunVisuals.Occupied, occupied);
    }

    private bool Valid(Run run, Link link)
    {
        var controlled = link.Connected ? link.Avatar : null;
        if (TerminatingOrDeleted(link.Body) || !_mobs.IsAlive(link.Body) || !Linked(link.Pod, run) ||
            !_containers.GetContainer(link.Pod, Slot).Contains(link.Body) ||
            !TryComp<MindComponent>(link.Mind, out var mind) || mind.OwnedEntity != link.Body ||
            mind.UserId != link.User || mind.VisitingEntity != controlled ||
            !TryComp<ActorComponent>(controlled ?? link.Body, out var actor) || actor.PlayerSession.UserId != link.User)
            return false;

        return link.Avatar is not { } avatar || (!TerminatingOrDeleted(avatar) &&
            _mobs.IsAlive(avatar) && (link.Connected
                ? Transform(avatar).MapUid == run.Map
                : Transform(avatar).MapUid == null && !HasComp<ActorComponent>(avatar)));
    }

    private void PrepareAvatar(Run run, Link link)
    {
        // Initialize the body in nullspace. Other players cannot see or interact with it yet.
        var avatar = Spawn("MobHuman");
        link.Avatar = avatar;
        AddComp<BitrunAvatarComponent>(avatar);
        AddComp<BitrunVirtualComponent>(avatar).Map = run.Map;
    }

    private void Connect(Run run, Link link, EntityUid avatar)
    {
        if (TerminatingOrDeleted(run.Grid) || TerminatingOrDeleted(run.Map) || _arenaMaps.IsPaused(run.Map))
        {
            Finish(run);
            return;
        }

        _spawning.EquipStartingGear(avatar, "SCMBitrunGear", raiseEvent: false);
        if (_actions.AddAction(avatar, "ActionSCMBitrunDisconnect") == null)
            throw new InvalidOperationException("Failed to add avatar disconnect action.");
        MarkVirtual(avatar, run.Map);
        _transform.SetCoordinates(avatar, run.Spawns[run.Connections]);
        _minds.Visit(link.Mind, avatar);
        link.Connected = true;
        if (!Valid(run, link))
        {
            link.Connected = false;
            Leave(run, link);
            return;
        }

        run.Connections++;
        _popup.PopupEntity(Loc.GetString("scm-bitrun-entered"), avatar, avatar);
    }

    private void MarkVirtual(EntityUid uid, EntityUid map)
    {
        EnsureComp<BitrunVirtualComponent>(uid).Map = map;
        _meta.AddFlag(uid, MetaDataFlags.ExtraTransformEvents);
        _arenaPvs.LimitDeletionToMap(uid, map);
        var children = Transform(uid).ChildEnumerator;
        while (children.MoveNext(out var child))
            MarkVirtual(child, map);
    }

    private void OnOrganRemoved(Entity<BitrunVirtualComponent> organ, ref OrganRemovedFromBodyEvent args)
    {
        // BrainSystem would otherwise transfer the visitor's mind into the detached virtual brain.
        if (HasComp<BrainComponent>(organ) && HasComp<BitrunAvatarComponent>(args.OldBody))
            Disconnect(args.OldBody);
    }

    private void OnVirtualMoved(Entity<BitrunVirtualComponent> ent, ref MapUidChangedEvent args)
    {
        // A container can cross maps without changing its children's parents.
        if (args.NewMap != ent.Comp.Map && args.Meta.EntityLifeStage < EntityLifeStage.Terminating)
            _movedVirtuals.Enqueue(ent.Owner);
    }

    private void CheckMovedVirtuals()
    {
        // Wait until reparenting is complete. An item can pass through nullspace during a transfer.
        while (_movedVirtuals.TryDequeue(out var uid))
        {
            if (TerminatingOrDeleted(uid) || !TryComp<BitrunVirtualComponent>(uid, out var item) ||
                Transform(uid).MapUid == item.Map)
                continue;

            if (HasComp<BitrunAvatarComponent>(uid))
                Disconnect(uid);
            QueueDel(uid);
        }
    }

    private void Disconnect(EntityUid uid)
    {
        if (_run is not { Phase: not BitrunPhase.Recovering } run)
            return;

        foreach (var link in run.Players)
        {
            if (link.Body != uid && link.Pod != uid && link.Avatar != uid)
                continue;

            Leave(run, link);
            return;
        }
    }

    private void Leave(Run run, Link link, bool success = false)
    {
        if (!run.Players.Remove(link))
            return;

        if (!link.Connected)
            run.Roster.Remove(link.User);

        if (link.Avatar is { } avatar)
        {
            if (TryComp<MindComponent>(link.Mind, out var mind) && mind.VisitingEntity == avatar)
                _minds.UnVisit(link.Mind, mind);

            var continuing = run.Players.Count > 0 && run.Phase != BitrunPhase.Recovering;
            if (continuing && !TerminatingOrDeleted(run.Grid) && !TerminatingOrDeleted(run.Module) &&
                _transform.ContainsEntity(avatar, run.Module))
                _transform.SetCoordinates(run.Module, run.ModuleSpawn);

            // On group exit the map deletion budget also covers avatars and their equipment.
            if (!TerminatingOrDeleted(avatar) && (continuing || Transform(avatar).MapUid != run.Map))
                QueueDel(avatar);
        }

        SetOccupied(link.Pod, false);
        if (!TerminatingOrDeleted(link.Body) && Transform(link.Body).MapUid is { } map && !TerminatingOrDeleted(map))
        {
            RemComp<BitrunBodyComponent>(link.Body);
            if (_containers.TryGetContainer(link.Pod, Slot, out var slot) && slot.Contains(link.Body))
                _containers.Remove(link.Body, slot, force: true);

            if (HasComp<ActorComponent>(link.Body))
                _popup.PopupEntity(Loc.GetString(success ? "scm-bitrun-completed" : "scm-bitrun-left"),
                    link.Body, link.Body);
        }

        if (run.Phase == BitrunPhase.Recovering)
            return;

        if (run.Players.Count == 0)
            Finish(run);
        else
            RefreshAll();
    }

    private void OnPlayerStatus(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus != SessionStatus.Disconnected || _run is not { } run)
            return;

        foreach (var link in run.Players)
        {
            if (link.User == args.Session.UserId)
            {
                Leave(run, link);
                return;
            }
        }
    }

    private void OnGhostAttempt(GhostAttemptHandleEvent args)
    {
        if (args.Handled || args.Mind.VisitingEntity is not { } avatar || !HasComp<BitrunAvatarComponent>(avatar))
            return;

        args.Handled = true;
        Disconnect(avatar);
    }

    private void OnBodyDeleted(Entity<BitrunBodyComponent> ent, ref EntityTerminatingEvent args) =>
        Disconnect(ent.Owner);

    private void OnAvatarDeleted(Entity<BitrunAvatarComponent> ent, ref EntityTerminatingEvent args) =>
        Disconnect(ent.Owner);

    private void OnBodyState(EntityUid uid, BitrunBodyComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            Disconnect(uid);
    }

    private void OnAvatarState(EntityUid uid, BitrunAvatarComponent component, MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            Disconnect(uid);
    }

    private void OnRemoved(EntityUid pod, BitrunPodComponent component, EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == Slot)
            Disconnect(pod);
    }

    private void OnDisconnectAction(EntityUid avatar, BitrunAvatarComponent component, BitrunDisconnectEvent args)
    {
        if (args.Handled || args.Performer != avatar)
            return;

        args.Handled = true;
        Disconnect(avatar);
    }

    private void OnEjectVerb(EntityUid uid, BitrunPodComponent component, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || _containers.GetContainer(uid, Slot).Count == 0)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Category = VerbCategory.Eject,
            Text = Loc.GetString("scm-bitrun-eject"),
            Act = () => Disconnect(uid),
        });
    }
}
