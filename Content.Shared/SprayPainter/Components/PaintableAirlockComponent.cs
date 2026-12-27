using Content.Shared.Roles;
using Content.Shared.SprayPainter.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.SprayPainter.Components;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)] // SCM
public sealed partial class PaintableAirlockComponent : Component
{
    /// <summary>
    /// Group of styles this airlock can be painted with, e.g. glass, standard or external.
    /// </summary>
    [DataField(required: true), AutoNetworkedField]
    public ProtoId<AirlockGroupPrototype> Group = string.Empty;

    /// <summary>
    /// Department this airlock is painted as, or none.
    /// Must be specified in prototypes for turf war to work.
    /// To better catch any mistakes, you need to explicitly state a non-styled airlock has a null department.
    /// </summary>
    [DataField(required: true), AutoNetworkedField]
    public ProtoId<DepartmentPrototype>? Department;

    // SCM-start
    [DataField, AutoNetworkedField]
    public Color PaintColor = Color.White;

    [DataField, AutoNetworkedField]
    public ProtoId<DepartmentPrototype>? OriginalDepartment;

    // Client-only, captured before replacing the native sprite.
    public Robust.Shared.Utility.ResPath? OriginalRsi;
    public Color? OriginalBaseColor;
    // SCM-end
}
