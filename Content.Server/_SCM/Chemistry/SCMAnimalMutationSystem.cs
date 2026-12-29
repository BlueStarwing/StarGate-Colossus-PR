using System.Linq;
using System.Text.RegularExpressions;
// SCM-start
using System.Numerics;
using Content.Server._EinsteinEngines.Language;
using Content.Server._EinsteinEngines.Traits.Assorted;
using Content.Server._Mono.PDV.Components;
using Content.Server._SCM.Delivery;
using Content.Server.Cargo.Components;
using Content.Server.Jobs;
using Content.Server.SizeAttribute;
using Content.Server.Traits.Assorted;
using Content.Server.Wagging;
using Content.Shared._EinsteinEngines.Language.Components;
using Content.Shared._Mono.Traits.Physical;
using Content.Shared._SCM.Cyberware;
using Content.Shared._SCM.Traits;
using Content.Shared._Shitmed.Cybernetics;
using Content.Shared.Body.Components;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Body.Prototypes;
using Content.Shared.Body.Systems;
using Content.Shared.DetailExaminable;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Roles;
using Content.Shared.Sprite;
using Content.Shared.Traits;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Serialization.Manager;
// SCM-end
using Content.Server._Mono.Cleanup;
using Content.Server._SCM.Body;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Server.Polymorph.Components;
using Content.Server.Polymorph.Systems;
using Content.Server.Popups;
using Content.Server.Speech;
using Content.Shared._NF.Bank.Components; // SCM
using Content.Shared._NF.Cloning; // SCM
using Content.Shared.Chat.Prototypes;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Implants;
using Content.Shared.Implants.Components;
using Content.Shared.Jittering;
using Content.Shared.Polymorph;
using Content.Shared.Rejuvenate;
using Content.Shared.Speech;
using Content.Shared.Speech.Components;
using Content.Shared.Wagging; // SCM
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._SCM.Chemistry;

public sealed partial class SCMAnimalMutationSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedJitteringSystem _jitter = default!;
    [Dependency] private BloodstreamSystem _blood = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    // SCM-start
    [Dependency] private SharedBodySystem _body = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private LanguageSystem _languages = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private ISerializationManager _serialization = default!;
    [Dependency] private DeliverySystem _delivery = default!;
    [Dependency] private WaggingSystem _wagging = default!;
    [Dependency] private SharedScaleVisualsSystem _scale = default!;
    // SCM-end
    [Dependency] private SharedHumanoidAppearanceSystem _appearance = default!;
    [Dependency] private SharedSubdermalImplantSystem _implants = default!;
    [Dependency] private PolymorphSystem _polymorph = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Linger = TimeSpan.FromMinutes(1);
    private TimeSpan _nextRepair;

    private static readonly string[] Mutagens =
    [
        "SCMFelinase", "SCMCaninase", "SCMProtofenidite", "SCMProtocanizite",
        "SCMKoshafedride", "SCMWufakendride", "SCMDecodrite", "SCMDemutator",
    ];

    private static readonly ProtoId<EmotePrototype>[] CatEmotes = ["Hiss", "Meow", "Mew", "Growl", "Purr"];
    private static readonly ProtoId<EmotePrototype>[] DogEmotes =
        ["Bark", "Snarl", "Whine", "Howl", "Awoo", "Growl", "Yip", "Whimper", "fox_trill"];

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SCMAnimalTransformationComponent, AccentGetEvent>(OnTransformedAccent);
        SubscribeLocalEvent<SCMAnimalTransformationComponent, PolymorphedEvent>(OnRevert);
        SubscribeLocalEvent<BloodstreamComponent, SolutionContainerChangedEvent>(OnChanged);
        SubscribeLocalEvent<SCMAnimalMutationComponent, ReagentMetabolizedEvent>(OnMetabolized);
        SubscribeLocalEvent<SCMAnimalMutationComponent, RejuvenateEvent>(OnRejuvenate);
        SubscribeLocalEvent<SCMAnimalMutationComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<SCMAnimalMutationComponent, AccentGetEvent>(OnAccent);
    }

    private void OnChanged(Entity<BloodstreamComponent> ent, ref SolutionContainerChangedEvent args)
    {
        if (args.SolutionId != ent.Comp.ChemicalSolutionName)
            return;

        var uid = ent.Owner;
        var blood = args.Solution;
        if (TryComp<SCMAnimalTransformationComponent>(uid, out var transformed))
        {
            var antidote = blood.GetTotalPrototypeQuantity("SCMDemutator") > 0 ||
                           blood.GetTotalPrototypeQuantity("SCMDecodrite") > 0;
            if (antidote && !transformed.AntidoteNotified)
                Notify(uid, "scm-mutation-immune");
            transformed.AntidoteNotified = antidote;
            return;
        }

        if (!TryComp<SCMAnimalMutationComponent>(uid, out var state))
        {
            if (!blood.Contents.Any(r => Mutagens.Contains(r.Reagent.Prototype)) ||
                !TryComp<HumanoidAppearanceComponent>(uid, out var human) || human.Species == "IPC" ||
                HasComp<PolymorphedEntityComponent>(uid))
                return;

            state = AddComp<SCMAnimalMutationComponent>(uid);
        }

        Evaluate(uid, state, blood);
    }

    private void OnMetabolized(Entity<SCMAnimalMutationComponent> ent, ref ReagentMetabolizedEvent args)
    {
        var id = args.Reagent.Id;
        if (!Mutagens.Contains(id))
            return;

        var state = ent.Comp;
        if ((state.BlockSpeech || !state.SpeechActive) && id is ("SCMFelinase" or "SCMCaninase") ||
            state.BlockTraits && id is ("SCMProtofenidite" or "SCMProtocanizite"))
            return;

        if (!state.Intake.TryGetValue(id, out var intake))
            state.Intake[id] = intake = new SCMAnimalIntake();

        intake.Doses.Enqueue((state.Age + Window, args.Amount));
        intake.Total += args.Amount;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<SCMAnimalMutationComponent>();
        while (query.MoveNext(out var uid, out var state))
        {
            state.Age += TimeSpan.FromSeconds(frameTime);
            if (state.Age < state.NextCheck)
                continue;

            state.NextCheck = state.Age + TimeSpan.FromSeconds(1);
            if (!TryComp<BloodstreamComponent>(uid, out var stream) ||
                !_solutions.TryGetSolution(uid, stream.ChemicalSolutionName, out _, out var blood))
                continue;

            Evaluate(uid, state, blood);
            // SCM-start
            // Change bodies outside solution callbacks, once metabolism has finished.
            if (state.Ready)
            {
                TransformBody(uid, state);
                continue;
            }
            // SCM-end

            if (state.Traits)
                EnsureFeatures(uid, state.Ears!, state.Tail!, null);
            if (!state.SpeechActive && !state.Traits && state.Intake.Count == 0 &&
                !blood.Contents.Any(r => Mutagens.Contains(r.Reagent.Prototype)))
                RemCompDeferred<SCMAnimalMutationComponent>(uid);
        }

        if (_timing.CurTime < _nextRepair)
            return;
        _nextRepair = _timing.CurTime + TimeSpan.FromSeconds(1);
        var bodies = EntityQueryEnumerator<SCMAnimalTransformationComponent>();
        while (bodies.MoveNext(out var uid, out var form))
            EnsureFeatures(uid, form.Ears, form.Tail, form.Snout);
    }

    private void OnRejuvenate(Entity<SCMAnimalMutationComponent> ent, ref RejuvenateEvent args)
    {
        var state = ent.Comp;
        state.Intake.Clear();
        state.SpeechUntil = state.TraitsUntil = TimeSpan.Zero;
        state.Ready = state.BlockSpeech = state.BlockTraits = false;
    }

    private void OnShutdown(Entity<SCMAnimalMutationComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Traits && !TerminatingOrDeleted(ent.Owner) && HasComp<HumanoidAppearanceComponent>(ent))
            SetTraits(ent.Owner, ent.Comp, false);
    }

    private void Notify(EntityUid uid, string key)
    {
        _popup.PopupEntity(Loc.GetString(key), uid, uid);
    }

    private bool Reached(EntityUid uid, SCMAnimalMutationComponent state, string id, int threshold, string? warning = null)
    {
        if (!state.Intake.TryGetValue(id, out var intake))
            return false;

        if (intake.Total >= threshold)
            return true;

        var close = intake.Total * 3 >= threshold * 2;
        if (close && !intake.Warned && warning != null)
            Notify(uid, warning);
        intake.Warned = close;
        return false;
    }

    private void Evaluate(EntityUid uid, SCMAnimalMutationComponent state, Solution blood)
    {
        foreach (var (id, intake) in state.Intake)
        {
            while (intake.Doses.TryPeek(out var dose) && dose.Expires <= state.Age)
                intake.Total -= intake.Doses.Dequeue().Amount;
            if (intake.Doses.Count == 0)
                state.Intake.Remove(id);
        }

        var cat = blood.GetTotalPrototypeQuantity("SCMFelinase");
        var dog = blood.GetTotalPrototypeQuantity("SCMCaninase");
        if (!state.PermanentSpeech && !state.SpeechActive && !state.Traits && cat != dog &&
            state.Feline != (cat > dog))
        {
            state.Feline = cat > dog;
            state.Ears = state.Tail = null;
        }

        var light = state.Feline ? "SCMFelinase" : "SCMCaninase";
        var medium = state.Feline ? "SCMProtofenidite" : "SCMProtocanizite";
        var heavy = state.Feline ? "SCMKoshafedride" : "SCMWufakendride";
        // An equal mixture cannot start either line. Once active, keep its identity until it fades.
        var first = state.Feline ? cat : dog;
        if (!state.SpeechActive && cat == dog)
            first = 0;
        var second = blood.GetTotalPrototypeQuantity(medium);
        state.BlockSpeech &= first > 0;
        state.BlockTraits &= second > 0;

        if (Reached(uid, state, "SCMDemutator", 20))
        {
            state.Intake.Remove("SCMDemutator");
            state.Intake.Remove(medium);
            state.Intake.Remove(heavy);
            state.BlockTraits = second > 0;
            if (state.PermanentTraits)
            {
                state.PermanentTraits = false;
                state.TraitsUntil = state.Age + Linger;
                Notify(uid, "scm-mutation-cure-traits");
            }
        }

        if (Reached(uid, state, "SCMDecodrite", 20))
        {
            state.Intake.Remove("SCMDecodrite");
            if (state.PermanentTraits)
                Notify(uid, "scm-mutation-blocked");
            else
            {
                state.Intake.Remove(light);
                state.BlockSpeech = first > 0;
                if (state.PermanentSpeech)
                {
                    state.PermanentSpeech = false;
                    state.SpeechUntil = state.Age + Linger;
                    Notify(uid, "scm-mutation-cure-speech");
                }
            }
        }

        if (!state.PermanentSpeech && !state.BlockSpeech &&
            Reached(uid, state, light, 50, "scm-mutation-warn-speech"))
        {
            state.PermanentSpeech = true;
            Notify(uid, "scm-mutation-lock-speech");
        }
        if (state.PermanentSpeech && !state.PermanentTraits && !state.BlockTraits &&
            Reached(uid, state, medium, 30, "scm-mutation-warn-traits"))
        {
            state.PermanentTraits = true;
            Notify(uid, "scm-mutation-lock-traits");
        }

        var active = state.PermanentSpeech || first > 0 || state.Age < state.SpeechUntil;
        if (active && !state.SpeechActive)
            Notify(uid, state.Feline ? "scm-mutation-speech-cat" : "scm-mutation-speech-dog");
        state.SpeechActive = active;

        var traits = state.PermanentTraits || state.Age < state.TraitsUntil ||
                     !state.BlockTraits && second > 0 && (state.PermanentSpeech || first >= 20);
        if (traits != state.Traits)
        {
            SetTraits(uid, state, traits);
            if (traits)
                _jitter.DoJitter(uid, TimeSpan.FromSeconds(5), true, amplitude: 3);
            Notify(uid, traits ? "scm-mutation-grow" : "scm-mutation-fade");
        }

        state.Ready = state.PermanentTraits && Reached(uid, state, heavy, 40, "scm-mutation-warn-body"); // SCM
    }

    private static Color Hair(HumanoidAppearanceComponent human)
    {
        if (human.MarkingSet.TryGetCategory(MarkingCategories.Hair, out var hair) &&
            hair.Count > 0 && hair[0].MarkingColors.Count > 0)
            return hair[0].MarkingColors[0];

        return human.CachedHairColor ?? human.SkinColor;
    }

    private static readonly string[] CatEars =
        ["FelinidEarsBasic", "FelinidEarsCurled", "FelinidEarsDroopy", "FelinidEarsFuzzy", "FelinidEarsTall", "FelinidEarsWide"];
    private static readonly string[] CatTails =
        ["FelinidTailBasic", "FelinidFluffyTail", "FelinidFluffyTailRings", "FelinidAlternativeTail"];
    private static readonly string[] DogEars =
        ["VulpEar", "VulpEarSharp", "VulpEarJackal", "VulpEarWolf", "VulpEarFox", "VulpEarFennec"];
    private static readonly string[] DogTails =
        ["VulpTail", "VulpTailAlt", "VulpTailLong", "VulpTailFox", "VulpTailBushy", "VulpTailCoyote", "VulpTailHusky"];
    private static readonly string[] Snouts = ["VulpSnout", "VulpSnoutSharp", "VulpSnoutVulpine"];

    private void EnsureFeatures(EntityUid uid, string ears, string tail, string? snout)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var human))
            return;

        var changed = Ensure(MarkingCategories.HeadTop, ears, human.SkinColor);
        changed |= Ensure(MarkingCategories.Tail, tail, Hair(human));
        if (snout != null)
            changed |= Ensure(MarkingCategories.Snout, snout, human.SkinColor);
        if (changed)
            Dirty(uid, human);

        bool Ensure(MarkingCategories category, string id, Color color)
        {
            var set = human.MarkingSet;
            if (set.TryGetCategory(category, out var list) && list.Count == 1 &&
                (list[0].MarkingId == id || category == MarkingCategories.Tail && list[0].MarkingId == id + "Animated"))
                return false;

            set.RemoveCategory(category);
            _appearance.AddMarking(uid, id, color, sync: false, forced: true);
            return true;
        }
    }

    private void SetTraits(EntityUid uid, SCMAnimalMutationComponent state, bool enable)
    {
        state.Traits = enable;
        var human = Comp<HumanoidAppearanceComponent>(uid);
        var set = human.MarkingSet;
        Swap(MarkingCategories.HeadTop, state.OriginalEars);
        Swap(MarkingCategories.Tail, state.OriginalTail);
        if (enable)
        {
            state.Ears ??= _random.Pick(state.Feline ? CatEars : DogEars);
            state.Tail ??= _random.Pick(state.Feline ? CatTails : DogTails);
            EnsureFeatures(uid, state.Ears, state.Tail, null);
        }
        else
            Dirty(uid, human);

        void Swap(MarkingCategories category, List<Marking> original)
        {
            if (enable && set.TryGetCategory(category, out var markings))
                original.AddRange(markings.Select(marking => new Marking(marking)));
            set.RemoveCategory(category);
            if (!enable)
            {
                foreach (var marking in original)
                    set.AddBack(category, marking);
                original.Clear();
            }
        }

        if (TryComp<SpeechComponent>(uid, out var speech))
        {
            if (enable)
            {
                foreach (var emote in state.Feline ? CatEmotes : DogEmotes)
                {
                    if (speech.AllowedEmotes.Contains(emote))
                        continue;
                    speech.AllowedEmotes.Add(emote);
                    state.AddedEmotes.Add(emote);
                }
            }
            else
            {
                foreach (var emote in state.AddedEmotes)
                    speech.AllowedEmotes.Remove(emote);
                state.AddedEmotes.Clear();
            }
            Dirty(uid, speech);
        }

        if (TryComp<VocalComponent>(uid, out var vocal))
        {
            if (enable)
            {
                state.OriginalVoice = vocal.EmoteSounds?.ID;
                var prefix = human.Sex == Sex.Female ? "Female" : "Male";
                vocal.EmoteSounds = _prototypes.Index<EmoteSoundsPrototype>(prefix + (state.Feline ? "Felinid" : "Vulpkanin"));
            }
            else
                vocal.EmoteSounds = state.OriginalVoice is { } sounds ? _prototypes.Index(sounds) : null;
            Dirty(uid, vocal);
        }
    }

    private static readonly string[] Meows = ["МЯУ", "МЯУ-МЯУ", "МЯФ", "МЯ"];
    private static readonly string[] Barks = ["ГАВ", "ГАВ-ГАВ", "ГАФ", "ГФ"];
    private static readonly Regex Letters = new("[рРлЛ]");
    private static readonly Regex Sentences = new(@"([^.!?]*)([.!?]+|$)");
    private static readonly Regex BetweenWords = new(@"(?<=\p{L}) +(?=\p{L})");

    private void OnAccent(EntityUid uid, SCMAnimalMutationComponent state, AccentGetEvent args)
    {
        if (!state.SpeechActive)
            return;

        Accentuate(args, state.Feline, state.Traits);
    }

    private void OnTransformedAccent(EntityUid uid, SCMAnimalTransformationComponent form, AccentGetEvent args)
    {
        Accentuate(args, form.Feline, true);
    }

    private void Accentuate(AccentGetEvent args, bool cat, bool traits)
    {
        var sounds = cat ? Meows : Barks;
        var text = cat
            ? args.Message.Replace('р', 'в').Replace('Р', 'В')
            : Letters.Replace(args.Message, m => m.Value switch
            {
                "л" => "р",
                "Л" => "Р",
                "р" => "ррр",
                _ => m.Index + 1 < args.Message.Length && char.IsUpper(args.Message[m.Index + 1]) ? "РРР" : "Ррр",
            });

        var calls = 3;
        var inserts = 2;
        args.Message = Sentences.Replace(text, match =>
        {
            var body = match.Groups[1].Value;
            var end = match.Groups[2].Value;
            if (traits && inserts > 0 && _random.Prob(0.45f))
            {
                var gaps = BetweenWords.Matches(body);
                if (gaps.Count > 0)
                {
                    body = body.Insert(gaps[_random.Next(gaps.Count)].Index, $", {_random.Pick(sounds).ToLowerInvariant()},");
                    inserts--;
                }
            }

            if (calls > 0 && end.Contains('!'))
            {
                var count = Math.Min(calls, end.Count(ch => ch == '!'));
                calls -= count;
                end = end.Replace("!", "");
                for (var i = 0; i < count; i++)
                    end += " " + _random.Pick(sounds) + "!";
            }
            else if (traits && calls > 0 && end == "." && body.Length > 0 &&
                     char.IsLetter(body[^1]) && (match.Index + match.Length == text.Length ||
                     char.IsWhiteSpace(text[match.Index + match.Length])))
            {
                end += cat ? " Мрр." : " Грр.";
                calls--;
            }

            return body + end;
        });
    }

    private void TransformBody(EntityUid uid, SCMAnimalMutationComponent state) // SCM
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var human) || human.Species == "IPC" || // SCM
            HasComp<PolymorphedEntityComponent>(uid))
            return;

        var species = state.Feline ? "Felinid" : "Vulpkanin";
        var config = new PolymorphConfiguration
        {
            Entity = "Mob" + species,
            Forced = true,
            TransferName = true,
            TransferHumanoidAppearance = true,
            Inventory = PolymorphInventoryChange.Transfer,
            PolymorphTheCritical = false,
            RevertOnCrit = false,
            RevertOnDeath = false,
        };
        // SCM-start
        config.CopiedComponents.Remove(Factory.GetComponentName<LanguageKnowledgeComponent>());
        config.CopiedComponents.Remove(Factory.GetComponentName<LanguageSpeakerComponent>());
        config.CopiedComponents.UnionWith(CharacterComponents(uid));
        var scale = HasComp<ScaleVisualsComponent>(uid)
            ? _scale.GetSpriteScale(uid)
            : new Vector2(human.Width, human.Height);
        // SCM-end

        if (_polymorph.PolymorphEntity(uid, config) is not { } body)
            return;

        var transformed = AddComp<SCMAnimalTransformationComponent>(body);
        transformed.OriginalSpecies = human.Species;
        transformed.Feline = state.Feline;
        transformed.AddedCleanupImmunity = !HasComp<CleanupImmuneComponent>(uid);
        EnsureComp<CleanupImmuneComponent>(uid);
        if (_polymorph.PausedMap is { } map)
            EnsureComp<CleanupImmuneComponent>(map);

        _appearance.SetSpecies(body, species);
        if (!state.Feline)
            _appearance.SetSkinColor(body, Hair(human));
        else
            _appearance.SetSkinColor(body, human.SkinColor);

        transformed.Ears = state.Ears!;
        transformed.Tail = state.Tail!;
        if (!state.Feline)
            transformed.Snout = _random.Pick(Snouts);
        var appearance = Comp<HumanoidAppearanceComponent>(body);
        // SCM-start
        // Profile height is relative to the species average. Keep the same height in cm.
        var ratio = _prototypes.Index(human.Species).AverageHeight / _prototypes.Index<SpeciesPrototype>(species).AverageHeight;
        appearance.Height = human.Height * ratio;
        Dirty(body, appearance);
        scale.Y *= ratio;
        _scale.SetSpriteScale(body, scale);
        // SCM-end
        appearance.MarkingSet.RemoveCategory(MarkingCategories.HeadTop);
        appearance.MarkingSet.RemoveCategory(MarkingCategories.Tail);
        EnsureFeatures(body, transformed.Ears, transformed.Tail, transformed.Snout);
        _wagging.UpdateWaggingAction(body, EnsureComp<WaggingComponent>(body), appearance); // SCM
        _jitter.DoJitter(body, TimeSpan.FromSeconds(8), true, amplitude: 4);
        Notify(body, "scm-mutation-complete");

        SetTraits(uid, state, false);
        RemComp<SCMAnimalMutationComponent>(uid);
        TransferBloodstream(uid, body);
        TransferImplants(uid, body);
        TransferCharacterState(uid, body); // SCM
    }

    private void OnRevert(Entity<SCMAnimalTransformationComponent> ent, ref PolymorphedEvent args)
    {
        if (!args.IsRevert)
            return;

        var original = args.NewEntity;
        if (ent.Comp.AddedCleanupImmunity)
            RemComp<CleanupImmuneComponent>(original);

        // SCM-start
        foreach (var name in CharacterComponents(ent.Owner))
        {
            var reg = Factory.GetRegistration(name);
            if (EntityManager.TryGetComponent(ent.Owner, reg.Idx, out var component) &&
                (component is ITransferredByCloning and not SizeAttributeComponent || !EntityManager.HasComponent(original, reg)))
                CopyComp(ent.Owner, original, component);
        }
        // SCM-end

        TransferBloodstream(ent.Owner, original);
        TransferImplants(ent.Owner, original);
        TransferCharacterState(ent.Owner, original); // SCM
    }

    // SCM-start
    private IEnumerable<string> CharacterComponents(EntityUid source)
    {
        var acquired = new HashSet<string>();
        foreach (var trait in _prototypes.EnumeratePrototypes<TraitPrototype>())
        {
            if (trait.Components == null)
                continue;

            acquired.UnionWith(trait.Components.Keys);
            foreach (var entry in trait.Components.Values)
            {
                if (entry.Component is AddComponentsAfterTimeComponent delayed)
                    acquired.UnionWith(delayed.AddComponentsOnSelection.Keys);
                if (entry.Component is AccentlessComponent accents)
                    acquired.UnionWith(accents.RemovedAccents.Keys);
            }
        }

        foreach (var job in _prototypes.EnumeratePrototypes<JobPrototype>())
        {
            foreach (var special in job.Special.OfType<AddComponentSpecial>())
                acquired.UnionWith(special.Components.Keys);
        }

        var native = Prototype(source)?.Components;
        foreach (var component in AllComps(source))
        {
            // Replaying spawn-only traits would generate duplicate equipment.
            if (component is BionicLegsComponent or PrybarProstheticsComponent or LiquorLifelineComponent
                or ForeignerTraitComponent or BuckleOnMapInitComponent or TraitOrganForEachPartComponent
                or LanguageKnowledgeComponent or LanguageSpeakerComponent
                or ChemicalDependencyComponent or NpcFactionMemberComponent)
                continue;

            var name = Factory.GetRegistration(component).Name;
            if (component is ITransferredByCloning or BankAccountComponent or DetailExaminableComponent or CargoSellBlacklistComponent ||
                acquired.Contains(name) && native?.ContainsKey(name) != true)
                yield return name;
        }
    }

    private void TransferCharacterState(EntityUid source, EntityUid target)
    {
        _delivery.TransferOrders(source, target);
        if (HasComp<AddComponentsAfterTimeComponent>(target))
            RemComp<AddComponentsAfterTimeComponent>(source);

        if (TryComp<ChemicalDependencyComponent>(source, out var addiction))
        {
            // Runtime withdrawal progress is not serialized. Do not roll another dependency on MapInit.
            var next = _serialization.CreateCopy(addiction, notNullableOverride: true);
            next.PickRandom = false;
            next.Dependencies = addiction.Dependencies;
            next.NextEffect = addiction.NextEffect;
            next.NextRelapsePopup = addiction.NextRelapsePopup;
            AddComp(target, next, overwrite: true);
            next.PickRandom = addiction.PickRandom;
            RemComp<ChemicalDependencyComponent>(source);
        }

        TransferAnatomy(source, target);

        // Only changes relative to the old species belong to the character.
        if (TryComp<NpcFactionMemberComponent>(source, out var factions) &&
            Prototype(source) is { } sourceProto &&
            sourceProto.TryComp<NpcFactionMemberComponent>(out var defaults, Factory))
        {
            foreach (var removed in defaults.Factions.Except(factions.Factions))
                _factions.RemoveFaction(target, removed.Id);
            _factions.AddFactions(target, factions.Factions.Except(defaults.Factions).ToHashSet());
        }

        if (TryComp<LanguageKnowledgeComponent>(source, out var known) &&
            TryComp<LanguageKnowledgeComponent>(target, out var learned) &&
            Prototype(source) is { } prototype &&
            prototype.TryComp<LanguageKnowledgeComponent>(out var native, Factory))
        {
            ApplyChanges(known.SpokenLanguages, native.SpokenLanguages, learned.SpokenLanguages);
            ApplyChanges(known.UnderstoodLanguages, native.UnderstoodLanguages, learned.UnderstoodLanguages);
            _languages.UpdateEntityLanguages(target);
            if (TryComp<LanguageSpeakerComponent>(source, out var speaker))
                _languages.SetLanguage(target, speaker.CurrentLanguage);
        }

        static void ApplyChanges<T>(List<T> current, List<T> original, List<T> destination)
        {
            destination.RemoveAll(item => original.Contains(item) && !current.Contains(item));
            destination.AddRange(current.Except(original).Except(destination).ToArray());
        }
    }

    private void TransferAnatomy(EntityUid source, EntityUid target)
    {
        if (!TryComp<BodyComponent>(source, out var body) ||
            body.Prototype is not { } id || !_prototypes.TryIndex(id, out BodyPrototype? template))
            return;

        var held = _hands.EnumerateHeld(target).ToArray();
        var destinations = _body.GetBodyChildren(target).ToArray();
        foreach (var (part, data) in _body.GetBodyChildren(source).ToArray())
        {
            if (data.Body != source)
                continue;

            var (other, otherData) = destinations.FirstOrDefault(p =>
                p.Component.PartType == data.PartType && p.Component.Symmetry == data.Symmetry);
            if (otherData?.Body != target)
                continue;

            var slot = _body.GetParentPartAndSlotOrNull(part)?.Slot ?? template.Root;
            template.Slots.TryGetValue(slot, out var native);
            if ((data.Mechanical || HasComp<CyberneticsComponent>(part)) && native?.Part?.Id != Prototype(part)?.ID &&
                data.PartType is BodyPartType.Arm or BodyPartType.Leg or BodyPartType.Hand or BodyPartType.Foot &&
                SwapProsthetic(part, other))
                continue;

            foreach (var (organ, component) in _body.GetPartOrgans(part, data).ToArray())
            {
                var oldSlot = component.SlotFor(data);
                var organId = Prototype(organ)?.ID;
                if (native?.Organs.GetValueOrDefault(oldSlot) == organId ||
                    !HasComp<CyberneticsComponent>(organ) && !HasComp<CyberwareHumanityComponent>(organ) &&
                    !HasComp<SubdermalImplantComponent>(organ) && !HasComp<HumanityChipComponent>(organ) &&
                    organId != "OrganDwarfLiver")
                    continue;

                var newSlot = component.SlotFor(otherData);
                if (!_body.CanInsertOrgan(other, newSlot))
                    _body.TryCreateOrganSlot(other, newSlot, out _);

                var existing = _body.GetPartOrgans(other, otherData)
                    .FirstOrDefault(o => o.Component.SlotFor(otherData) == newSlot);
                if (existing.Component != null && !_body.RemoveOrgan(existing.Id))
                    continue;

                if (!_body.InsertOrgan(other, organ, newSlot))
                {
                    if (existing.Component != null)
                        _body.InsertOrgan(other, existing.Id, newSlot);
                    continue;
                }

                if (existing.Component != null && !_body.InsertOrgan(part, existing.Id, oldSlot))
                    Log.Warning($"Could not swap {ToPrettyString(existing.Id)} into {oldSlot}");
            }
        }

        // Replacing a hand can release the item transferred by PolymorphSystem.
        foreach (var item in held)
        {
            if (!_containers.IsEntityInContainer(item))
                _hands.TryPickupAnyHand(target, item, checkActionBlocker: false);
        }
    }

    private bool SwapProsthetic(EntityUid part, EntityUid other)
    {
        if (_body.GetParentPartAndSlotOrNull(part) is not { } from ||
            _body.GetParentPartAndSlotOrNull(other) is not { } to)
            return false;

        // Detach hands/feet first. Removing their parent would otherwise drop them on the paused map.
        var children = new List<(EntityUid Parent, string Slot, EntityUid Child)>();
        foreach (var parent in new[] { part, other })
        {
            foreach (var (child, _) in _body.GetBodyPartChildren(parent).Skip(1).ToArray())
            {
                if (_body.GetParentPartAndSlotOrNull(child) is { } link && link.Parent == parent &&
                    _body.DetachPart(parent, link.Slot, child))
                    children.Add((parent, link.Slot, child));
            }
        }

        var swapped = _body.DetachPart(from.Parent, from.Slot, part) &&
                      _body.DetachPart(to.Parent, to.Slot, other) &&
                      _body.AttachPart(to.Parent, to.Slot, part) &&
                      _body.AttachPart(from.Parent, from.Slot, other);
        if (!swapped)
        {
            if (_body.GetParentPartOrNull(part) == to.Parent)
                _body.DetachPart(to.Parent, to.Slot, part);
            if (_body.GetParentPartOrNull(part) == null)
                _body.AttachPart(from.Parent, from.Slot, part);
            if (_body.GetParentPartOrNull(other) == null)
                _body.AttachPart(to.Parent, to.Slot, other);
        }

        // A natural hand fitted to a prosthetic arm still belongs to its original species.
        var keepNatural = swapped && children.Any(c => c.Parent == part &&
            !Comp<BodyPartComponent>(c.Child).Mechanical && !HasComp<CyberneticsComponent>(c.Child));
        foreach (var (parent, slot, child) in children)
        {
            var destination = keepNatural ? (parent == part ? other : part) : parent;
            if (!_body.AttachPart(destination, slot, child))
                Log.Warning($"Could not attach {ToPrettyString(child)} to {ToPrettyString(destination)}");
        }
        return swapped;
    }
    // SCM-end

    private void TransferImplants(EntityUid uid, EntityUid body)
    {
        if (TryComp<ImplantedComponent>(uid, out var implants))
        {
            foreach (var implant in implants.ImplantContainer.ContainedEntities.ToArray())
            {
                if (!TryComp<SubdermalImplantComponent>(implant, out var component))
                    continue;

                // SCM-start
                if (!_implants.TransferImplant((implant, component), body))
                    Log.Warning($"Could not transfer {ToPrettyString(implant)} to {ToPrettyString(body)}");
                // SCM-end
            }
        }
    }

    private void TransferBloodstream(EntityUid source, EntityUid target)
    {
        if (!TryComp<BloodstreamComponent>(source, out var oldBlood) ||
            !TryComp<BloodstreamComponent>(target, out var newBlood))
            return;

        if (_solutions.ResolveSolution(target, newBlood.BloodSolutionName, ref newBlood.BloodSolution, out var blood))
        {
            var missing = blood.Volume - newBlood.BloodMaxVolume * _blood.GetBloodLevelPercentage(source);
            if (missing > 0)
                _solutions.SplitSolution(newBlood.BloodSolution.Value, missing);
            else if (missing < 0)
                _blood.TryModifyBloodLevel(target, -missing);
        }

        _blood.TryModifyBleedAmount(target, oldBlood.BleedAmount - newBlood.BleedAmount);
        if (!_solutions.ResolveSolution(source, oldBlood.ChemicalSolutionName, ref oldBlood.ChemicalSolution, out var chemicals) ||
            !_solutions.ResolveSolution(target, newBlood.ChemicalSolutionName, ref newBlood.ChemicalSolution))
            return;

        // The original body is paused. Replace its stale dose on return without restarting the mutation.
        var remaining = chemicals.Clone();
        foreach (var reagent in Mutagens)
            remaining.RemoveReagent(reagent, remaining.Volume, ignoreReagentData: true);

        _solutions.RemoveAllSolution(newBlood.ChemicalSolution.Value);
        if (remaining.Volume > 0)
            _blood.TryAddToChemicals(target, remaining);
    }
}
