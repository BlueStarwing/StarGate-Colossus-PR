using Robust.Client.Graphics;
using Content.Shared.GameTicking; // SCM
using Content.Client.Shuttles.UI; // SCM

namespace Content.Client.Shuttles.Systems;

public sealed partial class ShuttleSystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    // SCM-start: only membership is shared by consoles of a ship. Arming is local to each pilot window.
    internal readonly Dictionary<NetEntity, HashSet<NetEntity>[]> GunGroupsByShip = new();

    internal event Action<NavScreen, int>? GunGroupsChanged;

    internal void NotifyGunGroupsChanged(NavScreen source, int slots) => GunGroupsChanged?.Invoke(source, slots);
    // SCM-end

    public override void Initialize()
    {
        base.Initialize();
        InitializeEmergency();
        SubscribeNetworkEvent<RoundRestartCleanupEvent>(_ => GunGroupsByShip.Clear()); // SCM
        _overlays.AddOverlay(new FtlArrivalOverlay());
    }

    public override void Shutdown()
    {
        GunGroupsChanged = null; // SCM
        GunGroupsByShip.Clear(); // SCM
        base.Shutdown();
        _overlays.RemoveOverlay<FtlArrivalOverlay>();
    }
}
