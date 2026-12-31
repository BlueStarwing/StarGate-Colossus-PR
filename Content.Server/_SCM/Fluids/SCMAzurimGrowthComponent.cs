// SCM-start
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server._SCM.Fluids;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class SCMAzurimGrowthComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan GrowAt;

    [DataField]
    public bool Finished;
}
// SCM-end
