// Copyright Rane (elijahrane@gmail.com) 2025
// All rights reserved. Relicensed under AGPL with permission

// SCM-start
using System.Numerics;
using Content.Shared._Mono.Radar;
using Content.Shared.Physics;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics;
// SCM-end
using Robust.Shared.Serialization;

namespace Content.Shared._Mono.FireControl;

/// <summary>
/// Event sent from server to client to visualize firing directions for a weapon
/// </summary>
[Serializable, NetSerializable]
public sealed class FireControlVisualizationEvent : EntityEventArgs
{
    /// <summary>
    /// Entity to visualize
    /// </summary>
    public NetEntity Entity { get; }
    
    /// <summary>
    /// Dictionary mapping direction angles (in degrees) to whether firing is possible
    /// </summary>
    public Dictionary<float, bool>? Directions { get; }
    
    /// <summary>
    /// Whether to enable (true) or disable (false) visualization
    /// </summary>
    public bool Enabled { get; }
    
    /// <summary>
    /// Constructor for enabling/updating visualization with data
    /// </summary>
    public FireControlVisualizationEvent(NetEntity entity, Dictionary<float, bool> directions)
    {
        Entity = entity;
        Directions = directions;
        Enabled = true;
    }
    
    /// <summary>
    /// Constructor for toggling visualization off
    /// </summary>
    public FireControlVisualizationEvent(NetEntity entity)
    {
        Entity = entity;
        Directions = null;
        Enabled = false;
    }
}

// SCM-start
/// <summary>Grid-local firing line used by the server and both radar displays.</summary>
public static class FireControlLine
{
    public const float MaxDistance = 500f;
    public const int Mask = (int) (CollisionGroup.Opaque | CollisionGroup.Impassable);
    public const string GunFootprint = "ship-gun-fire-line";

    public static float MountRadius(BlipConfig? config) => config is { } blip
        ? MathF.Max(0.5f, MathF.Min(blip.Bounds.Width, blip.Bounds.Height) / 2f)
        : 0.5f;

    // Overlapping mounts should still be able to fire away from one another.
    public static bool BlocksMount(Vector2 origin, Vector2 direction, Vector2 center, float distance)
        => distance > 0 || Vector2.Dot(center - origin, direction) > 0;

    private record struct State<TShield>(EntityUid Weapon, EntityUid Grid, Ray Ray, float Limit,
        EntityQuery<TransformComponent> Transforms, EntityQuery<TShield> Shields, bool FirstHit,
        float? Hit = null) where TShield : IComponent;

    public static float? Trace<TShield>(EntityUid weapon, EntityUid grid, BroadphaseComponent broadphase,
        in Ray ray, float length, EntityQuery<TransformComponent> transforms, EntityQuery<TShield> shields,
        bool firstHit) where TShield : IComponent
    {
        var state = new State<TShield>(weapon, grid, ray, length, transforms, shields, firstHit);
        broadphase.StaticTree.QueryRay(ref state, Check, ray);
        if (!firstHit || state.Hit == null)
            broadphase.DynamicTree.QueryRay(ref state, Check, ray);

        return state.Hit;
    }

    private static bool Check<TShield>(ref State<TShield> state, in FixtureProxy proxy, in Vector2 point,
        float distance) where TShield : IComponent
    {
        if (distance > state.Limit || proxy.Entity == state.Weapon)
            return true;

        if (proxy.FixtureId == GunFootprint)
        {
            if (!BlocksMount(state.Ray.Position, state.Ray.Direction, proxy.AABB.Center, distance))
                return true;
        }
        else if ((proxy.Fixture.CollisionLayer & Mask) == 0 || !proxy.Fixture.Hard)
            return true;

        if (state.Shields.HasComp(proxy.Entity) || state.Transforms.GetComponent(proxy.Entity).GridUid != state.Grid)
            return true;

        state.Hit = state.Limit = distance;
        return !state.FirstHit;
    }
}
// SCM-end
