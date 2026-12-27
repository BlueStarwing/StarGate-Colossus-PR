using Content.Shared.Actions;
using Robust.Shared.Serialization;

namespace Content.Shared._SCM.Bitrunning;

[Serializable, NetSerializable]
public enum BitrunVisuals : byte
{
    Occupied,
}

public sealed partial class BitrunDisconnectEvent : InstantActionEvent;
