using Robust.Shared.Map;

namespace Content.Shared.Construction.Conditions
{
    public interface IConstructionCondition
    {
        ConstructionGuideEntry? GenerateGuideEntry();
        bool Condition(EntityUid user, EntityCoordinates location, Direction direction);
    }

    // SCM-start
    // A tile edge must still be free when construction finishes.
    public interface ITileEdgeCondition : IConstructionCondition;
    // SCM-end
}
