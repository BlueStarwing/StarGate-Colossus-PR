using Content.Shared.EntityEffects;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes; // SCM
using JetBrains.Annotations;
using Robust.Shared.Prototypes;

namespace Content.Server._SCM.EntityEffects.EffectConditions;

[UsedImplicitly]
public sealed partial class NFIsHumanoid : EntityEffectCondition
{
    [DataField]
    public bool Invert;

    [DataField] public ProtoId<SpeciesPrototype>? Species; // SCM

    public override bool Condition(EntityEffectBaseArgs args)
    {
        // SCM-start
        return (args.EntityManager.TryGetComponent<HumanoidAppearanceComponent>(args.TargetEntity, out var appearance)
            && (Species == null || appearance.Species == Species.Value)) ^ Invert;
        // SCM-end
    }

    public override string GuidebookExplanation(IPrototypeManager prototype)
    {
        // SCM-start
        if (Species is {} species)
            return Loc.GetString("reagent-effect-condition-guidebook-species",
                ("species", Loc.GetString(prototype.Index(species).Name)), ("invert", Invert));
        // SCM-end

        return Loc.GetString("reagent-effect-condition-guidebook-is-humanoid", ("invert", Invert));
    }
}
