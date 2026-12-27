using System.Linq;
using Content.Server.Administration.Logs;
using Content.Shared.Materials;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Content.Server.Storage.Components; // Frontier
using Content.Server.Cargo.Systems; // Frontier
using Content.Server.Power.Components;
using Content.Server.Stack;
using Content.Shared.ActionBlocker;
using Content.Shared.Construction;
using Content.Shared.Database;
using JetBrains.Annotations;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

// Mono
using Content.Shared.Destructible;
// SCM-start
using Content.Shared._SCM.Stacks;
using Microsoft.Extensions.ObjectPool;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Utility;
using Content.Server._Mono.GridClaimer;
using Content.Server._SCM.Shuttles;
using Content.Server._WG.Planets;
using Content.Server.Cargo.Components;
using Content.Server.Physics.Controllers;
using Content.Server.Salvage.Expeditions;
using Content.Server.Shuttles.Components;
using Content.Shared._NF.Shipyard.Components;
using Content.Shared._WG.PlanetCities;
using Content.Shared._WG.Planets;
using Content.Shared.Shuttles.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Map.Components;
// SCM-end

namespace Content.Server.Materials;

/// <summary>
/// This handles <see cref="SharedMaterialStorageSystem"/>
/// </summary>
public sealed partial class MaterialStorageSystem : SharedMaterialStorageSystem
{
    [Dependency] private IAdminLogManager _adminLogger = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private StackSystem _stackSystem = default!;
    // SCM-start
    [Dependency] private WGLooseDebrisSystem _debris = default!;
    [Dependency] private DockIndexSystem _dockIndex = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;

    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;

    private const float StackMergeRange = 0.3f;
    private const LookupFlags StackFlags = LookupFlags.Dynamic | LookupFlags.Sundries;
    private readonly ObjectPool<HashSet<Entity<StackComponent>>> _stackSets =
        new DefaultObjectPool<HashSet<Entity<StackComponent>>>(new SetPolicy<Entity<StackComponent>>(), 2);

    protected override bool IsSalvageGrid(EntityUid grid)
    {
        // Only the ground itself qualifies. Ships visiting the same map have their own grid.
        if (HasComp<StationMemberComponent>(grid) || HasComp<ShipOwnershipComponent>(grid))
            return false;

        TryComp<WGPlanetCityGridComponent>(grid, out var city);
        if (city?.City.Id != null)
            return false;

        if (HasComp<MapComponent>(grid))
            return HasComp<SalvageExpeditionComponent>(grid) || HasComp<WGPlanetLayerComponent>(grid);

        // Settled wrecks and detached terrain do not carry the normal debris markers.
        if (city != null || HasComp<WGDetachedTerrainComponent>(grid))
        {
            if (HasComp<ShuttleDeedComponent>(grid) || TryComp<ClaimableGridComponent>(grid, out var claim) && claim.Claimed)
                return false;
        }
        else if (!_debris.IsDebris(grid))
            return false;

        // A pilot component survives the last pilot leaving.
        if (HasComp<ShipGridLockComponent>(grid) || HasComp<FTLComponent>(grid)
            || TryComp<PilotedShuttleComponent>(grid, out var pilot) && pilot.InputSources.Count != 0)
            return false;

        if (_dockIndex.DocksOn(grid) is not { } ports)
            return true;

        foreach (var port in ports)
        {
            if (TryComp<DockingComponent>(port, out var dock) && dock.Docked)
                return false;
        }

        return true;
    }

    protected override bool IsLooseSalvage(EntityUid grid, EntityUid item, TransformComponent transform)
    {
        if (transform.ParentUid != grid || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return false;

        // Local bounds avoid inflating the item's footprint on a rotated wreck.
        var bounds = _lookup.GetAABBNoContainer(item, transform.LocalPosition, transform.LocalRotation);
        foreach (var anchored in _map.GetLocalAnchoredEntities(grid, mapGrid, bounds))
        {
            if (!TryComp<CargoPalletComponent>(anchored, out var pallet) || (pallet.PalletType & BuySellType.Sell) == 0)
                continue;

            var pad = Transform(anchored);
            if (bounds.Intersects(_lookup.GetAABBNoContainer(anchored, pad.LocalPosition, pad.LocalRotation)))
                return false;
        }

        return true;
    }
    // SCM-end

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MaterialStorageComponent, MachineDeconstructedEvent>(OnDeconstructed);
        SubscribeLocalEvent<MaterialStorageComponent, DestructionEventArgs>(OnDestroyed); // Mono
        SubscribeLocalEvent<MaterialStorageComponent, PriceCalculationEvent>(OnPriceCalculation); // Frontier

        SubscribeAllEvent<EjectMaterialMessage>(OnEjectMessage);
    }

    private void OnDeconstructed(EntityUid uid, MaterialStorageComponent component, MachineDeconstructedEvent args)
    {
        if (!component.DropOnDeconstruct)
            return;

        DropAll((uid, component));
    }

    // Mono
    private void OnDestroyed(Entity<MaterialStorageComponent> ent, ref DestructionEventArgs args)
    {
        if (!ent.Comp.DropOnDestroy)
            return;

        DropAll(ent);
    }

    // Mono
    public void DropAll(Entity<MaterialStorageComponent> ent)
    {
        var coord = Transform(ent).Coordinates;

        foreach (var (material, amount) in ent.Comp.Storage)
            SpawnMultipleFromMaterial(amount, material, coord);
    }

    // Start Frontier: add value of contents to appraisal price
    private void OnPriceCalculation(EntityUid uid, MaterialStorageComponent component, ref PriceCalculationEvent ev)
    {
        foreach (var (materialProto, amount) in component.Storage)
        {
            if (!_prototypeManager.TryIndex<MaterialPrototype>(materialProto, out var material))
            {
                Log.Error("Failed to index material prototype " + materialProto);
                continue;
            }
            ev.Price += material.Price * amount;
        }
    }
    // End Frontier: add value of contents to appraisal price

    private void OnEjectMessage(EjectMaterialMessage msg, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } player)
            return;

        var uid = GetEntity(msg.Entity);

        if (!TryComp<MaterialStorageComponent>(uid, out var component))
            return;

        if (!Exists(uid))
            return;

        if (!_actionBlocker.CanInteract(player, uid))
            return;

        if (!component.CanEjectStoredMaterials || !_prototypeManager.TryIndex<MaterialPrototype>(msg.Material, out var material))
            return;

        var volume = 0;
        var sheetsToExtract = 0; // SCM

        if (material.StackEntity != null)
        {
            if (!_prototypeManager.Index<EntityPrototype>(material.StackEntity).TryComp<PhysicalCompositionComponent>(out var composition, EntityManager.ComponentFactory))
                return;

            var volumePerSheet = composition.MaterialComposition.FirstOrDefault(kvp => kvp.Key == msg.Material).Value;
            sheetsToExtract = Math.Min(msg.SheetsToExtract, _stackSystem.GetMaxCount(material.StackEntity)); // SCM

            volume = sheetsToExtract * volumePerSheet;
        }

        if (volume <= 0 || !TryChangeMaterialAmount(uid, msg.Material, -volume))
            return;

        // Frontier
        // If we made it this far, turn off the magnet before spawning materials
        if (TryComp<MaterialStorageMagnetPickupComponent>(uid, out var magnet))
        {
            magnet.MagnetEnabled = false;
        }
        // end Frontier

        // SCM-start
        if (material.StackEntity is { } output && HasComp<MaterialReclaimerComponent>(uid))
        {
            DispenseReclaimed(output, sheetsToExtract, Transform(uid).Coordinates);
            return;
        }
        // SCM-end

        var mats = SpawnMultipleFromMaterial(volume, material, Transform(uid).Coordinates, out _);
        foreach (var mat in mats.Where(mat => !TerminatingOrDeleted(mat)))
        {
            _stackSystem.TryMergeToContacts(mat);
        }
    }

    public override bool TryInsertMaterialEntity(EntityUid user,
        EntityUid toInsert,
        EntityUid receiver,
        MaterialStorageComponent? storage = null,
        MaterialComponent? material = null,
        PhysicalCompositionComponent? composition = null)
    {
        if (!Resolve(receiver, ref storage) || !Resolve(toInsert, ref material, ref composition, false))
            return false;
        if (TryComp<ApcPowerReceiverComponent>(receiver, out var power) && !power.Powered)
            return false;
        if (!base.TryInsertMaterialEntity(user, toInsert, receiver, storage, material, composition))
            return false;
        // SCM-start: the magnet (user == receiver) moves up to 15 items per scan, no sound, popup and log for each one
        if (user != receiver) // Goobstation - for automation to not spam popups
        {
            _audio.PlayPvs(storage.InsertingSound, receiver);
            _popup.PopupEntity(Loc.GetString("machine-insert-item", ("user", user), ("machine", receiver),
                ("item", toInsert)), receiver);

            // Logging
            TryComp<StackComponent>(toInsert, out var stack);
            var count = stack?.Count ?? 1;
            _adminLogger.Add(LogType.Action,
                LogImpact.Low,
                $"{ToPrettyString(user):player} inserted {count} {ToPrettyString(toInsert):inserted} into {ToPrettyString(receiver):receiver}");
        }
        // SCM-end
        //QueueDel(toInsert); // Frontier
        Del(toInsert); // Frontier: delete immediately, don't queue
        return true;
    }

    // Frontier: partial stack insertion
    public override bool TryInsertMaxPossibleMaterialEntity(EntityUid user,
        EntityUid toInsert,
        EntityUid receiver,
        out bool empty,
        MaterialStorageComponent? storage = null,
        MaterialComponent? material = null,
        PhysicalCompositionComponent? composition = null)
    {
        empty = false;
        if (!Resolve(receiver, ref storage) || !Resolve(toInsert, ref material, ref composition, false))
            return false;
        if (TryComp<ApcPowerReceiverComponent>(receiver, out var power) && !power.Powered)
            return false;
        // Cache old count
        var initialCount = TryComp<StackComponent>(toInsert, out var stack) ? stack.Count : 1;
        if (!base.TryInsertMaxPossibleMaterialEntity(user, toInsert, receiver, out empty, storage, material, composition))
            return false;
        _audio.PlayPvs(storage.InsertingSound, receiver);
        _popup.PopupEntity(Loc.GetString("machine-insert-item", ("user", user), ("machine", receiver),
            ("item", toInsert)), receiver);

        // Logging
        var newCount = stack?.Count ?? 0;
        _adminLogger.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(user):player} inserted {initialCount - newCount} item(s) from {ToPrettyString(toInsert):inserted} into {ToPrettyString(receiver):receiver}");
        if (empty)
            Del(toInsert);
        return true;
    }
    // End Frontier: partial stack insertion

    /// <summary>
    ///     Spawn an amount of a material in stack entities.
    ///     Note the 'amount' is material dependent.
    ///     1 biomass = 1 biomass in its stack,
    ///     but 100 plasma = 1 sheet of plasma, etc.
    /// </summary>
    public List<EntityUid> SpawnMultipleFromMaterial(int amount, string material, EntityCoordinates coordinates)
    {
        return SpawnMultipleFromMaterial(amount, material, coordinates, out _);
    }

    /// <summary>
    ///     Spawn an amount of a material in stack entities.
    ///     Note the 'amount' is material dependent.
    ///     1 biomass = 1 biomass in its stack,
    ///     but 100 plasma = 1 sheet of plasma, etc.
    /// </summary>
    public List<EntityUid> SpawnMultipleFromMaterial(int amount, string material, EntityCoordinates coordinates, out int overflowMaterial)
    {
        overflowMaterial = 0;
        if (!_prototypeManager.TryIndex<MaterialPrototype>(material, out var stackType))
        {
            Log.Error("Failed to index material prototype " + material);
            return new List<EntityUid>();
        }

        return SpawnMultipleFromMaterial(amount, stackType, coordinates, out overflowMaterial);
    }

    /// <summary>
    ///     Spawn an amount of a material in stack entities.
    ///     Note the 'amount' is material dependent.
    ///     1 biomass = 1 biomass in its stack,
    ///     but 100 plasma = 1 sheet of plasma, etc.
    /// </summary>
    [PublicAPI]
    public List<EntityUid> SpawnMultipleFromMaterial(int amount, MaterialPrototype materialProto, EntityCoordinates coordinates)
    {
        return SpawnMultipleFromMaterial(amount, materialProto, coordinates, out _);
    }

    /// <summary>
    ///     Spawn an amount of a material in stack entities.
    ///     Note the 'amount' is material dependent.
    ///     1 biomass = 1 biomass in its stack,
    ///     but 100 plasma = 1 sheet of plasma, etc.
    /// </summary>
    public List<EntityUid> SpawnMultipleFromMaterial(int amount, MaterialPrototype materialProto, EntityCoordinates coordinates, out int overflowMaterial)
    {
        // SCM-start
        var count = GetMaterialUnits(amount, materialProto, out overflowMaterial);
        return count > 0 && materialProto.StackEntity is { } output
            ? _stackSystem.SpawnMultiple(output, count, coordinates)
            : new List<EntityUid>();
    }

    internal void DispenseReclaimed(EntProtoId output, int units, EntityCoordinates position, EntityUid? input = null)
    {
        // A count change can trigger another reclaim, so each call needs its own candidates.
        var candidates = _stackSets.Get();
        try
        {
            var prototype = _prototypeManager.Index(output);
            if (prototype.TryComp<StackComponent>(out var source, EntityManager.ComponentFactory) &&
                !source.Lingering && !source.Unlimited && !prototype.TryComp<UnitStackComponent>(out _, EntityManager.ComponentFactory))
            {
                // Automatic output keeps the old radius. UI withdrawals only top up at the outlet.
                _lookup.GetEntitiesInRange(position, StackMergeRange, candidates, StackFlags);
                foreach (var (uid, stack) in candidates)
                {
                    if (stack.StackTypeId != source.StackTypeId || !CanReceive(uid, stack, input, position.EntityId) ||
                        HasComp<UnitStackComponent>(uid) ||
                        (input == null && !Transform(uid).Coordinates.Equals(position)))
                        continue;

                    var add = Math.Min(units, _stackSystem.GetAvailableSpace(stack));
                    if (add <= 0)
                        continue;

                    _stackSystem.SetCount(uid, stack.Count + add, stack);
                    units -= add;
                    if (units == 0)
                        return;
                }
            }

            foreach (var donor in _stackSystem.SpawnMultiple(output, units, position))
            {
                if (!TryComp<StackComponent>(donor, out var stack) || EntityManager.IsQueuedForDeletion(donor))
                    continue;

                var transform = Transform(donor);
                if (transform.ParentUid != position.EntityId && HasComp<MapGridComponent>(position.EntityId))
                {
                    // Startup traversal can pick another grid at the same world position.
                    var traversal = transform.GridTraversal;
                    try
                    {
                        transform.GridTraversal = false;
                        _transform.SetCoordinates(donor, position);
                    }
                    finally
                    {
                        transform.GridTraversal = traversal;
                    }
                }

                if (transform.ParentUid != position.EntityId || TerminatingOrDeleted(donor) || EntityManager.IsQueuedForDeletion(donor))
                    continue;

                candidates.Clear();
                _lookup.GetEntitiesIntersecting(transform.MapID, _physics.GetWorldAABB(donor), candidates, StackFlags);
                foreach (var (uid, recipient) in candidates)
                {
                    if (uid == donor || recipient.StackTypeId != stack.StackTypeId ||
                        !CanReceive(uid, recipient, input, position.EntityId))
                        continue;

                    _stackSystem.TryAdd(donor, uid, stack, recipient);
                    if (stack.Count == 0 || TerminatingOrDeleted(donor) || EntityManager.IsQueuedForDeletion(donor))
                        break;
                }
            }
        }
        finally
        {
            _stackSets.Return(candidates);
        }
    }

    private bool CanReceive(EntityUid uid, StackComponent stack, EntityUid? input, EntityUid parent)
    {
        if (uid == input || stack.Count <= 0 || stack.Lingering || stack.Unlimited ||
            TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid) ||
            (MetaData(uid).Flags & MetaDataFlags.InContainer) != 0)
            return false;

        var transform = Transform(uid);
        return !transform.Anchored && transform.ParentUid == parent;
    }

    internal int GetMaterialUnits(int amount, MaterialPrototype material, out int remainder)
    {
        remainder = 0;
        if (amount <= 0 || material.StackEntity is not { } output)
            return 0;

        var prototype = _prototypeManager.Index(output);
        if (!prototype.TryComp<PhysicalCompositionComponent>(out var composition, EntityManager.ComponentFactory))
            return 0;

        return Math.DivRem(amount, composition.MaterialComposition[material.ID], out remainder);
    }
    // SCM-end

    /// <summary>
    /// Eject a material out of this storage. The internal counts are updated.
    /// Material that cannot be ejected stays in storage. (e.g. only have 50 but a sheet needs 100).
    /// </summary>
    /// <param name="entity">The entity with storage to eject from.</param>
    /// <param name="material">The material prototype to eject.</param>
    /// <param name="maxAmount">The maximum amount to eject. If not given, as much as possible is ejected.</param>
    /// <param name="coordinates">The position where to spawn the created sheets. If not given, they're spawned next to the entity.</param>
    /// <param name="component">The storage component on <paramref name="entity"/>. Resolved automatically if not given.</param>
    /// <returns>The stack entities that were spawned.</returns>
    public List<EntityUid> EjectMaterial(
        EntityUid entity,
        string material,
        int? maxAmount = null,
        EntityCoordinates? coordinates = null,
        MaterialStorageComponent? component = null)
    {
        if (!Resolve(entity, ref component))
            return new List<EntityUid>();

        coordinates ??= Transform(entity).Coordinates;

        var amount = GetMaterialAmount(entity, material, component);
        if (maxAmount != null)
            amount = Math.Min(maxAmount.Value, amount);

        var spawned = SpawnMultipleFromMaterial(amount, material, coordinates.Value, out var overflow);

        TryChangeMaterialAmount(entity, material, -(amount - overflow), component);
        return spawned;
    }

    /// <summary>
    /// Eject all material stored in an entity, with the same mechanics as <see cref="EjectMaterial"/>.
    /// </summary>
    /// <param name="entity">The entity with storage to eject from.</param>
    /// <param name="coordinates">The position where to spawn the created sheets. If not given, they're spawned next to the entity.</param>
    /// <param name="component">The storage component on <paramref name="entity"/>. Resolved automatically if not given.</param>
    /// <returns>The stack entities that were spawned.</returns>
    public List<EntityUid> EjectAllMaterial(
        EntityUid entity,
        EntityCoordinates? coordinates = null,
        MaterialStorageComponent? component = null)
    {
        if (!Resolve(entity, ref component))
            return new List<EntityUid>();

        coordinates ??= Transform(entity).Coordinates;

        var allSpawned = new List<EntityUid>();
        foreach (var material in component.Storage.Keys.ToArray())
        {
            var spawned = EjectMaterial(entity, material, null, coordinates, component);
            allSpawned.AddRange(spawned);
        }

        return allSpawned;
    }
}
