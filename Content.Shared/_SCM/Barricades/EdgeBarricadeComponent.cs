using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._SCM.Barricades;

[RegisterComponent, NetworkedComponent]
public sealed partial class EdgeBarricadeComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class BarricadeKitComponent : Component
{
    [DataField(required: true)]
    public EntProtoId<EdgeBarricadeComponent> Barricade;
}
