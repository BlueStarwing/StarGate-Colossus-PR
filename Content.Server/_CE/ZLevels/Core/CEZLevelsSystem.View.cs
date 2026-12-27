/*
 * This file is sublicensed under MIT License
 * https://github.com/space-wizards/space-station-14/blob/master/LICENSE.TXT
 */

using System.Numerics;
using Content.Shared._CE.ZLevels.Core.Components;
using Content.Shared._CE.ZLevels.Core.EntitySystems;
using Content.Shared._WG.Planets; // WOLFGATE(Planets)
using Content.Shared.Actions;
using Content.Shared.IdentityManagement;
using Content.Shared.Movement.Components; // SCM
using Content.Shared.Popups;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._CE.ZLevels.Core;

public sealed partial class CEZLevelsSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private ViewSubscriberSystem _viewSubscriber = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedEyeSystem _eyeSystem = default!;

    private readonly EntProtoId _zEyeProto = "CEZLevelEye";

    private readonly TimeSpan _zLevelViewerUpdateRate = TimeSpan.FromSeconds(1f);
    private TimeSpan _nextZLevelViewerUpdate = TimeSpan.Zero;

    private readonly HashSet<EntityUid> _dirtyViewers = new();
    // SCM-start
    private bool _refreshAllViewers;
    private readonly HashSet<EntityUid> _changedViewNetworks = new();
    private TimeSpan _nextCeilingCheck;
    // SCM-end

    private void InitView()
    {
        SubscribeLocalEvent<PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<PlayerDetachedEvent>(OnPlayerDetached);

        SubscribeLocalEvent<CEZLevelViewerComponent, MapInitEvent>(OnViewerInit);
        SubscribeLocalEvent<CEZLevelViewerComponent, ComponentRemove>(OnCompRemove);

        SubscribeLocalEvent<CEZLevelViewerComponent, MapUidChangedEvent>(OnViewerMapUidChanged);
        SubscribeLocalEvent<CEZPhysicsComponent, CEZLevelFallMapEvent>(OnZLevelFall);
    }

    private void UpdateView(float frameTime)
    {
        UpdateDirtyViewers();

        // SCM-start: a deck can move or be rebuilt over a stationary observer.
        if (_timing.CurTime >= _nextCeilingCheck)
        {
            _nextCeilingCheck = _timing.CurTime + TimeSpan.FromSeconds(0.2);
            var looking = EntityQueryEnumerator<CEZLevelViewerComponent>();
            while (looking.MoveNext(out var observer, out var view))
            {
                if (!view.LookUp || Transform(observer).MapUid is { } map &&
                    TryMapUp(map, out _) && !HasOpaqueAbove(observer, map))
                    continue;

                view.LookUp = false;
                DirtyField(observer, view, nameof(CEZLevelViewerComponent.LookUp));
            }
        }
        // SCM-end

        if (_timing.CurTime < _nextZLevelViewerUpdate)
            return;
        _nextZLevelViewerUpdate = _timing.CurTime + _zLevelViewerUpdateRate;

        var query = EntityQueryEnumerator<CEZLevelViewerComponent, EyeComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var viewer, out var srcEye, out var xform))
        {
            // SCM-start
            if (viewer.Eyes.Count == 0)
                continue;

            var (position, baseScale) = ViewerOrigin(uid, xform, srcEye);
            // SCM-end
            foreach (var eye in viewer.Eyes)
            {
                // Eyes die with their map.
                if (TerminatingOrDeleted(eye))
                    continue;

                _transform.SetWorldPosition(eye, position); // SCM
                var eyeMap = Transform(eye).MapUid;
                SetViewerEyeScale(eye, // SCM
                    xform.MapUid is { } viewerMap && eyeMap is { } eyeMapUid
                        ? GetZEyePvsScale(viewerMap, eyeMapUid, baseScale)
                        : baseScale);
            }
        }
    }

    // SCM-start
    private (Vector2 Position, float Scale) ViewerOrigin(EntityUid uid, TransformComponent xform, EyeComponent? eye)
    {
        // The helm already folds its zoom into PvsScale. Remote views put it on the camera.
        if (ShuttleCameraOrigin(uid, xform.MapUid, eye) is { } camera)
            return camera;

        var position = _transform.GetWorldPosition(xform);
        if (eye == null)
            return (position, 1f);

        // Mechs and observers can expand the viewport independently of PVS.
        // Vehicles and helms already include that distance in their eye scale.
        var zoom = TryComp<ContentEyeComponent>(uid, out var content) ? content.TargetZoom : eye.Zoom;
        return (position, MathF.Max(eye.PvsScale, MathF.Max(zoom.X, zoom.Y)));
    }

    private void QueueMapViewerUpdates(EntityUid? map)
    {
        if (TryComp<CEZMapComponent>(map, out var level))
            _changedViewNetworks.Add(level.NetworkUid);
        else
            QueueAllViewerUpdates();
    }

    private bool ViewerNetworkChanged(EntityUid uid)
    {
        var map = Transform(uid).MapUid;
        if (TryComp<CEZTransitMapComponent>(map, out var transit))
            map = transit.LowerMap ?? transit.UpperMap;

        return TryComp<CEZMapComponent>(map, out var level) && _changedViewNetworks.Contains(level.NetworkUid);
    }

    private void QueueAllViewerUpdates()
    {
        _refreshAllViewers = true;
    }

    private void UpdateDirtyViewers()
    {
        // A convoy can create and retire several transit maps before one view update.
        if (_refreshAllViewers || _changedViewNetworks.Count != 0)
        {
            var query = AllEntityQuery<CEZLevelViewerComponent>();
            while (query.MoveNext(out var uid, out _))
            {
                if (_refreshAllViewers || ViewerNetworkChanged(uid))
                    _dirtyViewers.Add(uid);
            }

            _changedViewNetworks.Clear();
            _refreshAllViewers = false;
        }
        // SCM-end

        if (_dirtyViewers.Count == 0)
            return;

        foreach (var uid in _dirtyViewers)
        {
            if (TerminatingOrDeleted(uid) || !TryComp<CEZLevelViewerComponent>(uid, out var viewer))
                continue;

            UpdateViewer((uid, viewer));
        }

        _dirtyViewers.Clear();
    }

    private void OnViewerInit(Entity<CEZLevelViewerComponent> ent, ref MapInitEvent args)
    {
        _actions.AddAction(ent, ref ent.Comp.ActionEntity, ent.Comp.ActionId);
        _meta.AddFlag(ent, MetaDataFlags.ExtraTransformEvents);
    }

    private void OnCompRemove(Entity<CEZLevelViewerComponent> ent, ref ComponentRemove args)
    {
        // SCM-start: this action belongs to the viewer, not to the body left behind.
        if (ent.Comp.ActionEntity is { } id && _actions.TryGetActionData(id, out var action, false) &&
            (action.AttachedEntity == null || action.AttachedEntity == ent.Owner))
        {
            _actions.RemoveAction(id);
            if (action.AttachedEntity == null && !TerminatingOrDeleted(id) && Transform(id).ParentUid == ent.Owner)
                QueueDel(id);
        }
        // SCM-end
        _meta.RemoveFlag(ent, MetaDataFlags.ExtraTransformEvents);
        _dirtyViewers.Remove(ent.Owner);

        foreach (var eye in ent.Comp.Eyes)
        {
            QueueDel(eye);
        }
    }

    private void OnPlayerAttached(PlayerAttachedEvent ev)
    {
        var viewer = EnsureComp<CEZLevelViewerComponent>(ev.Entity);
        UpdateViewer((ev.Entity, viewer));
    }

    private void OnPlayerDetached(PlayerDetachedEvent ev)
    {
        RemComp<CEZLevelViewerComponent>(ev.Entity);
    }

    private void OnViewerMapUidChanged(Entity<CEZLevelViewerComponent> ent, ref MapUidChangedEvent args)
    {
        // "Why don't you just move the viewer here" Because doing that causes a really stupid crash (I miss you already, Fable) that deferring it mitigates.
        _dirtyViewers.Add(ent.Owner);
    }

    private void UpdateViewer(Entity<CEZLevelViewerComponent> ent)
    {
        var eyes = ent.Comp.Eyes;
        // SCM-start
        var xform = Transform(ent);
        var map = xform.MapUid;
        if (map is null || !TryComp<ActorComponent>(ent, out var actor))
        {
            foreach (var eye in eyes)
                QueueDel(eye);
            eyes.Clear();
            return;
        }

        if (eyes.Count == 0 && !HasComp<CEZMapComponent>(map) && !HasComp<CEZTransitMapComponent>(map))
            return;

        Dictionary<EntityUid, EntityUid>? previous = null;
        if (eyes.Count > 0)
        {
            previous = new(eyes.Count);
            foreach (var eye in eyes)
            {
                if (TerminatingOrDeleted(eye) || EntityManager.IsQueuedForDeletion(eye))
                    continue;

                if (!actor.PlayerSession.ViewSubscriptions.Contains(eye)
                    || Transform(eye).MapUid is not { } parent
                    || Transform(eye).ParentUid != parent
                    || !previous.TryAdd(parent, eye))
                    QueueDel(eye);
            }
            eyes.Clear();
        }
        // SCM-end

        var (globalPos, pvsScale) = ViewerOrigin(ent, xform, CompOrNull<EyeComponent>(ent)); // SCM
        var coveredMaps = new HashSet<EntityUid> { map.Value };

        var wgAbove = map.Value; // WOLFGATE(Caverns): the level above the next eye, for the ground cap below.
        for (var i = 1; i <= MaxZLevelsBelowRendering; i++)
        {
            if (WgEyesStopUnder(ent, map.Value, wgAbove, globalPos, pvsScale)) // WOLFGATE(Caverns): under a ground layer, eyes only on its cavern and only while a hole is in view.
                break;

            if (!TryMapOffset(map.Value, -i, out var mapUidBelow))
                break;

            EnsureViewerEye(previous, eyes, actor, map.Value, mapUidBelow, globalPos, pvsScale);
            coveredMaps.Add(mapUidBelow);
            wgAbove = mapUidBelow; // WOLFGATE(Caverns): track the level above the next eye.
        }

        // We constantly load the upper z-level for the client so that you can quickly look up and climb stairs without PVS lag.
        if (TryMapUp(map.Value, out var aboveMapUid))
        {
            EnsureViewerEye(previous, eyes, actor, map.Value, aboveMapUid, globalPos, pvsScale);
            coveredMaps.Add(aboveMapUid);
        }

        // Also handle transit maps that are within viewrange.
        var transitQuery = EntityQueryEnumerator<CEZTransitMapComponent>();
        while (transitQuery.MoveNext(out var transitUid, out var transitComp))
        {
            if (transitUid == map.Value)
                continue;

            if (TerminatingOrDeleted(transitUid) || EntityManager.IsQueuedForDeletion(transitUid))
                continue;

            if (transitComp.LowerMap is { } transitLower && coveredMaps.Contains(transitLower) ||
                transitComp.UpperMap is { } transitUpper && coveredMaps.Contains(transitUpper))
            {
                EnsureViewerEye(previous, eyes, actor, map.Value, transitUid, globalPos, pvsScale);
            }
        }

        // SCM-start
        if (previous != null)
        {
            foreach (var stale in previous.Values)
                QueueDel(stale);
        }
    }

    private void EnsureViewerEye(Dictionary<EntityUid, EntityUid>? previous, HashSet<EntityUid> eyes,
        ActorComponent actor, EntityUid viewerMap, EntityUid targetMap, Vector2 globalPos, float pvsScale)
    {
        if (previous != null && previous.Remove(targetMap, out var existing))
        {
            _transform.SetWorldPosition(existing, globalPos);
            SetViewerEyeScale(existing, GetZEyePvsScale(viewerMap, targetMap, pvsScale));
            eyes.Add(existing);
            return;
        }
        // SCM-end

        var newEye = SpawnAtPosition(_zEyeProto, new EntityCoordinates(targetMap, globalPos));

        Transform(newEye).GridTraversal = false;
        SetViewerEyeScale(newEye, GetZEyePvsScale(viewerMap, targetMap, pvsScale)); // SCM
        _viewSubscriber.AddViewSubscriber(newEye, actor.PlayerSession);
        eyes.Add(newEye);
    }

    // SCM-start: without an Eye the server uses scale 1. Only add the component when zoom requires it.
    private void SetViewerEyeScale(EntityUid uid, float scale)
    {
        if (!TryComp<EyeComponent>(uid, out var eye))
        {
            if (scale == 1f)
                return;

            eye = EnsureComp<EyeComponent>(uid);
        }

        _eyeSystem.SetPvsScale((uid, eye), scale);
    }
    // SCM-end

    private float GetZEyePvsScale(EntityUid viewerMap, EntityUid eyeMap, float baseScale)
    {
        if (!TryComp<CEZMapComponent>(eyeMap, out var eyeZ))
            return baseScale;

        int viewerDepth;
        if (TryComp<CEZMapComponent>(viewerMap, out var viewerZ))
            viewerDepth = viewerZ.Depth;
        else if (TryComp<CEZTransitMapComponent>(viewerMap, out var transit) &&
                 TryComp<CEZMapComponent>(transit.LowerMap, out var lowerZ))
            viewerDepth = lowerZ.Depth + 1;
        else
            return baseScale;

        var levelsBelow = viewerDepth - eyeZ.Depth;
        if (levelsBelow <= 0)
            return baseScale;

        return baseScale / WGPlanetView.LayerScale(WGPlanetView.Shrink(EntityManager, eyeMap), -levelsBelow); // WOLFGATE(Planets): a planet's lower layers are drawn smaller, so their eyes see wider
    }

    private void OnZLevelFall(Entity<CEZPhysicsComponent> ent, ref CEZLevelFallMapEvent args)
    {
        // A dirty trick: we call PredictedPopup on the falling entity on SERVER.
        // This means that the one who is falling does not see the popup itself, but everyone around them does. This is what we need.
        _popup.PopupPredictedCoordinates(Loc.GetString("ce-zlevel-falling-popup", ("name", Identity.Name(ent, EntityManager))), Transform(ent).Coordinates, ent);
    }
}
