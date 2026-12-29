using Content.Shared._SCM.Shuttles.Events;

namespace Content.Client.Shuttles.UI;

public sealed partial class ShuttleConsoleWindow
{
    public event Action<NetEntity>? OnRadarMenuRequest;
    public event Action<NetEntity>? OnRadarFollow;
    // SCM-start
    public event Action<NetEntity?>? OnMissileLock;
    public void SetMissileLock(NetEntity? grid) => NavContainer.SetMissileLock(grid);
    // SCM-end
    public event Action<NetEntity>? OnRadarCall;

    private void InitializeRadarMenu()
    {
        NavContainer.OnRadarMenuRequest += grid => OnRadarMenuRequest?.Invoke(grid);
        NavContainer.OnRadarFollow += FollowRadarTarget; // SCM
        NavContainer.OnMissileLock += grid => OnMissileLock?.Invoke(grid); // SCM
        NavContainer.OnRadarCall += target => OnRadarCall?.Invoke(target);
        MapContainer.OnRadarMenuRequest += grid => OnRadarMenuRequest?.Invoke(grid);
        MapContainer.OnRadarFollow += FollowRadarTarget; // SCM
        MapContainer.OnRadarCall += target => OnRadarCall?.Invoke(target);
    }

    // SCM-start
    private void FollowRadarTarget(NetEntity grid)
    {
        if (!MapContainer.CourseBlocked)
            OnRadarFollow?.Invoke(grid);
    }
    // SCM-end

    public void ShowRadarMenu(ShuttleRadarMenuMessage msg)
    {
        NavContainer.ShowRadarMenu(msg);
        MapContainer.ShowRadarMenu(msg);
    }
}
