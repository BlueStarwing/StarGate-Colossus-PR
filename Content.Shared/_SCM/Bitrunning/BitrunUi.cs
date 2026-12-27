using Robust.Shared.Serialization;

namespace Content.Shared._SCM.Bitrunning;

[Serializable, NetSerializable]
public enum BitrunUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public enum BitrunPhase : byte
{
    Idle,
    Recruiting,
    Preparing,
    Running,
    Recovering,
    Offline,
    Busy,
}

[Serializable, NetSerializable]
public sealed class BitrunState(
    BitrunPhase phase,
    bool pod,
    int players,
    TimeSpan deadline,
    Guid session,
    bool canAct) : BoundUserInterfaceState
{
    public BitrunPhase Phase { get; } = phase;
    public bool Pod { get; } = pod;
    public int Players { get; } = players;
    public TimeSpan Deadline { get; } = deadline;
    public Guid Session { get; } = session;
    public bool CanAct { get; } = canAct;
}

[Serializable, NetSerializable]
public sealed class BitrunRequest(Guid session) : BoundUserInterfaceMessage
{
    public Guid Session { get; } = session;
}
