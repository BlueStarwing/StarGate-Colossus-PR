using Robust.Shared.Prototypes;

namespace Content.Server._SCM.Bitrunning;

[RegisterComponent]
public sealed partial class BitrunConsoleComponent : Component
{
    [DataField] public TimeSpan Recovery = TimeSpan.FromMinutes(1);
    [DataField] public TimeSpan Duration = TimeSpan.FromMinutes(12);
    [DataField] public EntProtoId Reward = "SheetSteel1";
}

[RegisterComponent]
public sealed partial class BitrunPodComponent : Component;

[RegisterComponent]
public sealed partial class BitrunReceiverComponent : Component;

[RegisterComponent]
public sealed partial class BitrunModuleComponent : Component;

[RegisterComponent]
public sealed partial class BitrunBodyComponent : Component;

[RegisterComponent]
public sealed partial class BitrunAvatarComponent : Component;

[RegisterComponent]
public sealed partial class BitrunVirtualComponent : Component
{
    public EntityUid Map;
}
