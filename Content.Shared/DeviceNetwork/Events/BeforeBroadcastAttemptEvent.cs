using Content.Shared.DeviceNetwork.Components;

namespace Content.Shared.DeviceNetwork.Events;

/// <summary>
/// Sent to the sending entity before broadcasting network packets to recipients
/// </summary>
// SCM-start
public sealed class BeforeBroadcastAttemptEvent : EntityEventArgs, ICancellableEvent
{
    public bool Cancelled { get; set; }
    public void Cancel() => Cancelled = true;
    public void Uncancel() => Cancelled = false;
    // SCM-end

    public readonly IReadOnlySet<DeviceNetworkComponent> Recipients;
    public HashSet<DeviceNetworkComponent>? ModifiedRecipients;

    public BeforeBroadcastAttemptEvent(IReadOnlySet<DeviceNetworkComponent> recipients)
    {
        Recipients = recipients;
    }
}
