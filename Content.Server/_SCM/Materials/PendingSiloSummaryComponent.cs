using Content.Shared.Stacks;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._SCM.Materials;

[RegisterComponent, AutoGenerateComponentPause, Access(typeof(SiloMagnetPickupSystem))]
public sealed partial class PendingSiloSummaryComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ShowAt;

    public readonly Dictionary<(ProtoId<StackPrototype>? Stack, string? ItemName), long> Totals = new();
}
