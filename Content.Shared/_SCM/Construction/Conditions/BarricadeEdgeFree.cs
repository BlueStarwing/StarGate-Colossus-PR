using Content.Shared._SCM.Barricades;
using Content.Shared.Construction;
using Content.Shared.Construction.Conditions;
using JetBrains.Annotations;
using Robust.Shared.Map;

namespace Content.Shared._SCM.Construction.Conditions;

[UsedImplicitly, DataDefinition]
public sealed partial class BarricadeEdgeFree : IConstructionCondition
{
    public bool Condition(EntityUid user, EntityCoordinates location, Direction direction)
    {
        return IoCManager.Resolve<IEntityManager>().System<EdgeBarricadeSystem>().CanPlace(location, direction);
    }

    public ConstructionGuideEntry GenerateGuideEntry() => new() { Localization = "scm-barricade-blocked" };
}
