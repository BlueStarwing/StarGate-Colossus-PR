using System.Numerics;
using Content.Server.GameTicking;
using Content.Server.Salvage.Expeditions;
using Content.Server.Salvage.Expeditions.Structure;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Events;
using Content.Shared.Chat;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Salvage.Expeditions;
using Robust.Shared.Map;
using Content.Shared.Shuttles.Components;
using Content.Shared.Localizations;
using Content.Shared.Station.Components;
// SCM-start
using Content.Server.Shuttles.Systems;
using Content.Shared.Mind.Components;
using Content.Shared.Shuttles.Systems;
// SCM-end
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Utility;
using Content.Shared.Coordinates;
using Content.Server._SCM.Salvage; // SCM
using Content.Server._SCM.Maps; // SCM

namespace Content.Server.Salvage;

public sealed partial class SalvageSystem
{
    /*
     * Handles actively running a salvage expedition.
     */

    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private ExpeditionHudSystem _expeditionHud = default!; // SCM
    [Dependency] private GradualMapDeletionSystem _gradualMapDeletion = default!; // SCM
    [Dependency] private DockingSystem _docking = default!; // SCM
    private void InitializeRunner()
    {
        SubscribeLocalEvent<FTLRequestEvent>(OnFTLRequest);
        SubscribeLocalEvent<FTLStartedEvent>(OnFTLStarted);
        SubscribeLocalEvent<FTLCompletedEvent>(OnFTLCompleted);
        SubscribeLocalEvent<FTLComponent, ComponentRemove>(OnReturnFtlRemoved); // SCM
        SubscribeLocalEvent<ConsoleFTLAttemptEvent>(OnConsoleFTLAttempt);
    }

    private void OnConsoleFTLAttempt(ref ConsoleFTLAttemptEvent ev)
    {
        if (!TryComp(ev.Uid, out TransformComponent? xform) ||
            !TryComp<SalvageExpeditionComponent>(xform.MapUid, out var salvage))
        {
            return;
        }

        // TODO: This is terrible but need bluespace harnesses or something.
        var query = EntityQueryEnumerator<HumanoidAppearanceComponent, MobStateComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var _, out var mobState, out var mobXform))
        {
            if (mobXform.MapUid != xform.MapUid)
                continue;

            // Don't count unidentified humans (loot) or anyone you murdered so you can still maroon them once dead.
            if (_mobState.IsDead(uid, mobState))
                continue;

            // Okay they're on salvage, so are they on the shuttle.
            if (mobXform.GridUid != ev.Uid)
            {
                ev.Cancelled = true;
                ev.Reason = Loc.GetString("salvage-expedition-not-all-present");
                return;
            }
        }
    }

    /// <summary>
    /// Announces status updates to salvage crewmembers on the state of the expedition.
    /// </summary>
    private void Announce(EntityUid mapUid, string text)
    {
        var mapId = Comp<MapComponent>(mapUid).MapId;

        // I love TComms and chat!!!
        _chat.ChatMessageToManyFiltered(
            Filter.BroadcastMap(mapId),
            ChatChannel.Radio,
            text,
            text,
            _mapSystem.GetMapOrInvalid(mapId),
            false,
            true,
            null);
    }

    private void OnFTLRequest(ref FTLRequestEvent ev)
    {
        if (!HasComp<SalvageExpeditionComponent>(ev.MapUid) ||
            !TryComp<FTLDestinationComponent>(ev.MapUid, out var dest))
        {
            return;
        }

        // Only one shuttle can occupy an expedition.
        dest.Enabled = false;
        _shuttleConsoles.RefreshShuttleConsoles();
    }

    private void OnFTLCompleted(ref FTLCompletedEvent args)
    {
        if (!TryComp<SalvageExpeditionComponent>(args.MapUid, out var component))
            return;

        // SCM-start: retain the arriving vessel even if its station is later disbanded.
        component.ArrivedShuttle = args.Entity;
        component.NextReturnAttempt = TimeSpan.Zero;
        component.ReturnAttempts = 0;
        // SCM-end

        // Frontier
        if (TryComp<SalvageExpeditionDataComponent>(component.Station, out var data))
        {
            data.CanFinish = true;
            UpdateConsoles(component.Station, data);
        }
        // Frontier

        // Someone FTLd there so start announcement
        if (component.Stage != ExpeditionStage.Added)
            return;

        Announce(args.MapUid, Loc.GetString("salvage-expedition-announcement-countdown-minutes", ("duration", (component.EndTime - _timing.CurTime).Minutes)));

        var directionLocalization = ContentLocalizationManager.FormatDirection(component.DungeonLocation.GetDir()).ToLower();

        if (component.DungeonLocation != Vector2.Zero)
            Announce(args.MapUid, Loc.GetString("salvage-expedition-announcement-dungeon", ("direction", directionLocalization)));

        component.Stage = ExpeditionStage.Running;
        Dirty(args.MapUid, component);
    }

    private void OnFTLStarted(ref FTLStartedEvent ev)
    {
        // Started a mining mission so work out exempt entities
        if (TryComp<SalvageMiningExpeditionComponent>(
                _mapSystem.GetMapOrInvalid(_transform.GetMapId(ev.TargetCoordinates)),
                out var mining))
        {
            var ents = new List<EntityUid>();
            var xformQuery = GetEntityQuery<TransformComponent>();
            MiningTax(ents, ev.Entity, mining, xformQuery);
            mining.ExemptEntities = ents;
        }

        // SCM-start
        if (!TryComp<SalvageExpeditionComponent>(ev.FromMapUid, out var expedition))
            return;

        if (TryComp<SalvageExpeditionDataComponent>(expedition.Station, out var station))
            station.CanFinish = false;

        // Instant drives raise this event before moving. Check once after the transfer.
        expedition.CheckDeparture = true;
        expedition.NextReturnAttempt = TimeSpan.Zero;
    }

    private void OnReturnFtlRemoved(Entity<FTLComponent> ent, ref ComponentRemove args)
    {
        // A cancelled startup has no FTLStarted event. Recheck on the next update.
        if (ent.Comp.State != FTLState.Cooldown &&
            _xformQuery.TryGetComponent(ent.Owner, out var xform) &&
            TryComp<SalvageExpeditionComponent>(xform.MapUid, out var expedition))
            expedition.NextReturnAttempt = TimeSpan.Zero;
    }

    private void DeleteExpeditionMap(EntityUid map)
    {
        RemCompDeferred<SalvageExpeditionComponent>(map);
        _gradualMapDeletion.QueueDelete(map);
    }

    private const int MaxReturnAttempts = 3;

    private HashSet<EntityUid> GetReturnShuttles(EntityUid map, SalvageExpeditionComponent expedition)
    {
        var ships = new HashSet<EntityUid>();
        if (expedition.ArrivedShuttle is { } arrived)
            ships.Add(arrived);

        if (TryComp<StationDataComponent>(expedition.Station, out var station))
            ships.UnionWith(station.Grids);

        // A detached section with a living player must not be deleted with the wreckage.
        var crew = AllEntityQuery<MindContainerComponent, MobStateComponent, TransformComponent>();
        while (crew.MoveNext(out var mob, out var mind, out var state, out var xform))
        {
            if (xform.MapUid == map && xform.GridUid is { } grid && grid != map &&
                mind.HasMind && !_mobState.IsDead(mob, state))
                ships.Add(grid);
        }

        return ships;
    }

    internal void UpdateExpeditionReturn(EntityUid map, SalvageExpeditionComponent expedition, MapId destination)
    {
        var now = _timing.CurTime;
        if (now < expedition.NextReturnAttempt)
            return;

        var checkDeparture = expedition.CheckDeparture;
        expedition.CheckDeparture = false;
        var remaining = expedition.EndTime - now;
        var returning = remaining.TotalSeconds <= _shuttle.DefaultStartupTime + 0.5f;
        var startup = Math.Clamp((float) remaining.TotalSeconds - 0.5f, 0f, _shuttle.DefaultStartupTime);
        var occupied = false;
        var attempted = false;
        var blocked = false;
        List<Vector2>? gridCoords = null;
        foreach (var uid in GetReturnShuttles(map, expedition))
        {
            if (uid == map || !TryComp<ShuttleComponent>(uid, out var shuttle) ||
                !_xformQuery.TryGetComponent(uid, out var xform) || xform.MapUid != map)
                continue;

            occupied = true;
            if (!returning || expedition.ReturnAttempts >= MaxReturnAttempts ||
                TryComp<FTLComponent>(uid, out var ftl) && ftl.State != FTLState.Cooldown)
                continue;

            attempted = true;
            if (!_mapSystem.TryGetMap(destination, out var target) || target == map ||
                _shuttle.WgRefusesFtlDeparture(uid))
            {
                blocked = true;
                continue;
            }

            // Share one destination scan across ships departing together.
            if (gridCoords == null)
            {
                gridCoords = new List<Vector2>();
                var grids = AllEntityQuery<MapGridComponent, TransformComponent>();
                while (grids.MoveNext(out _, out _, out var grid))
                {
                    if (grid.MapID == destination)
                        gridCoords.Add(_transform.GetWorldPosition(grid));
                }
            }

            // CanFTL refuses linked ships on expeditions. Leave empty wrecks behind.
            _docking.UndockDocks(uid);
            if (ftl != null)
                RemComp<FTLComponent>(uid);

            var drop = PickReturnLocation(gridCoords);
            _shuttle.FTLToCoordinates(uid, shuttle, new EntityCoordinates(target.Value, drop), 0f, startup, 50f);
            if (HasComp<FTLComponent>(uid))
                gridCoords.Add(drop);
            else
                blocked = true;
        }

        if (!occupied)
        {
            if (checkDeparture || remaining <= TimeSpan.Zero)
                DeleteExpeditionMap(map);
            else
                expedition.NextReturnAttempt = expedition.EndTime;
            return;
        }

        if (!returning)
            return;

        // A jump already in progress consumes no attempts. Wake on departure or cancellation.
        if (attempted)
            expedition.ReturnAttempts++;

        if (expedition.CheckDeparture)
            return;

        if (!blocked || expedition.ReturnAttempts >= MaxReturnAttempts)
        {
            expedition.NextReturnAttempt = TimeSpan.MaxValue;
            if (blocked)
                Log.Warning($"Expedition {map} could not return after {MaxReturnAttempts} attempts. Keeping the map and its crew.");
            return;
        }

        expedition.NextReturnAttempt = now + TimeSpan.FromSeconds(expedition.ReturnAttempts);
    }

    private Vector2 PickReturnLocation(List<Vector2> positions)
    {
        const float minDistance = 200f;
        var drop = Vector2.Zero;
        for (var attempt = 0; attempt < 20; attempt++)
        {
            drop = _random.NextVector2(750f, 3500f);
            var clear = true;
            foreach (var position in positions)
            {
                if (Vector2.DistanceSquared(position, drop) >= minDistance * minDistance)
                    continue;

                clear = false;
                break;
            }

            if (clear)
                break;
        }

        return drop;
    }
    // SCM-end

    // Runs the expedition
    private void UpdateRunner()
    {
        // Generic missions
        var query = EntityQueryEnumerator<SalvageExpeditionComponent>();

        // Run the basic mission timers (e.g. announcements, auto-FTL, completion, etc)
        while (query.MoveNext(out var uid, out var comp))
        {
            // SCM-start
            if (_timing.CurTime < comp.NextReturnAttempt)
                continue;
            // SCM-end
            var remaining = comp.EndTime - _timing.CurTime;
            var audioLength = _audio.GetAudioLength(comp.SelectedSong);

            if (comp.Stage < ExpeditionStage.FinalCountdown && remaining < TimeSpan.FromSeconds(45))
            {
                comp.Stage = ExpeditionStage.FinalCountdown;
                Dirty(uid, comp);
                Announce(uid, Loc.GetString("salvage-expedition-announcement-countdown-seconds", ("duration", TimeSpan.FromSeconds(45).Seconds)));
            }
            else if (comp.Stage < ExpeditionStage.MusicCountdown && comp.Stream == null && remaining < audioLength) // Frontier
            {
                var audio = _audio.PlayPvs(comp.Sound, uid);
                comp.Stream = audio?.Entity;
                _audio.SetMapAudio(audio);
                comp.Stage = ExpeditionStage.MusicCountdown;
                Dirty(uid, comp);
                Announce(uid, Loc.GetString("salvage-expedition-announcement-countdown-minutes", ("duration", audioLength.Minutes)));
            }
            else if (comp.Stage < ExpeditionStage.Countdown && remaining < TimeSpan.FromMinutes(5))
            {
                comp.Stage = ExpeditionStage.Countdown;
                Dirty(uid, comp);
                Announce(uid, Loc.GetString("salvage-expedition-announcement-countdown-minutes", ("duration", TimeSpan.FromMinutes(5).Minutes)));
            }
            // SCM-start
            if (comp.CheckDeparture || remaining.TotalSeconds <= _shuttle.DefaultStartupTime + 0.5f)
                UpdateExpeditionReturn(uid, comp, _gameTicker.DefaultMap);
            // SCM-end
        }

        // Mining missions: NOOP since it's handled after ftling

        // Structure missions
        var structureQuery = EntityQueryEnumerator<SalvageStructureExpeditionComponent, SalvageExpeditionComponent>();

        while (structureQuery.MoveNext(out var uid, out var structure, out var comp))
        {
            if (comp.Completed)
                continue;

            var structureAnnounce = false;

            for (var i = 0; i < structure.Structures.Count; i++)
            {
                var objective = structure.Structures[i];

                if (Deleted(objective))
                {
                    structure.Structures.RemoveSwap(i);
                    structureAnnounce = true;
                }
            }

            if (structureAnnounce)
            {
                Announce(uid, Loc.GetString("salvage-expedition-structure-remaining", ("count", structure.Structures.Count)));
            }

            if (structure.Structures.Count == 0)
            {
                comp.Completed = true;
                Announce(uid, Loc.GetString("salvage-expedition-completed"));
            }

            if (structureAnnounce || comp.Completed) // SCM: expedition HUD
                _expeditionHud.SetObjectives(uid, structure.Structures.Count, comp.Completed);
        }

        // Elimination missions
        var eliminationQuery = EntityQueryEnumerator<SalvageEliminationExpeditionComponent, SalvageExpeditionComponent>();
        while (eliminationQuery.MoveNext(out var uid, out var elimination, out var comp))
        {
            if (comp.Completed)
                continue;

            var announce = false;

            for (var i = 0; i < elimination.Megafauna.Count; i++)
            {
                var mob = elimination.Megafauna[i];

                if (Deleted(mob) || _mobState.IsDead(mob))
                {
                    elimination.Megafauna.RemoveSwap(i);
                    announce = true;
                }
            }

            if (announce)
            {
                Announce(uid, Loc.GetString("salvage-expedition-megafauna-remaining", ("count", elimination.Megafauna.Count)));
            }

            if (elimination.Megafauna.Count == 0)
            {
                comp.Completed = true;
                Announce(uid, Loc.GetString("salvage-expedition-completed"));
            }

            if (announce || comp.Completed) // SCM: expedition HUD
                _expeditionHud.SetObjectives(uid, elimination.Megafauna.Count, comp.Completed);
        }
    }
}
