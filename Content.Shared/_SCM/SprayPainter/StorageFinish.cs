using Content.Shared.SprayPainter;

namespace Content.Shared._SCM.SprayPainter;

public enum StorageGroup : byte
{
    Crate,
    SecureCrate,
    Locker,
    SecureLocker,
    Wall,
    SecureWall,
    Canister,
}

/// <summary>Only these finishes may be selected. An empty key restores the object's own artwork.</summary>
public sealed record StorageFinish(StorageGroup Group, string Body, string? Door = null)
{
    public static SprayPainterSampleTarget Category(StorageGroup group) =>
        group switch
        {
            StorageGroup.Crate or StorageGroup.SecureCrate => SprayPainterSampleTarget.Crates,
            StorageGroup.Canister => SprayPainterSampleTarget.Canisters,
            _ => SprayPainterSampleTarget.Lockers,
        };

    private bool IsCrate => Category(Group) == SprayPainterSampleTarget.Crates;
    public string Base => IsCrate ? "base" : Body;
    public string Closed => IsCrate ? "closed" : $"{Door ?? Body}_door";
    public string Open => IsCrate ? "open" : $"{Body}_open";
    public string Path => Group switch
    {
        StorageGroup.Canister => "_NF/Structures/Storage/canister.rsi",
        StorageGroup.Crate when Body == "milequipment" => "_Mono/Structures/Storage/Crates/milequipment.rsi",
        StorageGroup.Crate or StorageGroup.SecureCrate => $"Structures/Storage/Crates/{Body}.rsi",
        StorageGroup.Wall or StorageGroup.SecureWall when Body == "o2n2" || Door == "chem"
            => "_NF/Structures/Storage/wall_locker.rsi",
        StorageGroup.Wall or StorageGroup.SecureWall => "Structures/Storage/wall_locker.rsi",
        _ => "Structures/Storage/closet.rsi",
    };

    public static readonly IReadOnlyDictionary<string, StorageFinish> Catalog = new Dictionary<string, StorageFinish>
    {
        ["crate-generic"] = new(StorageGroup.Crate, "generic"),
        ["crate-plastic"] = new(StorageGroup.Crate, "plastic"),
        ["crate-wood"] = new(StorageGroup.Crate, "wood"),
        ["crate-medical"] = new(StorageGroup.Crate, "medical"),
        ["crate-engineering"] = new(StorageGroup.Crate, "engineering"),
        ["crate-electrical"] = new(StorageGroup.Crate, "electrical"),
        ["crate-hydroponics"] = new(StorageGroup.Crate, "hydroponics"),
        ["crate-science"] = new(StorageGroup.Crate, "science"),
        ["crate-surgery"] = new(StorageGroup.Crate, "surgery"),
        ["crate-milequipment"] = new(StorageGroup.Crate, "milequipment"),
        ["securecrate-secure"] = new(StorageGroup.SecureCrate, "secure"),
        ["securecrate-medicalcrate-secure"] = new(StorageGroup.SecureCrate, "medicalcrate_secure"),
        ["securecrate-engicrate-secure"] = new(StorageGroup.SecureCrate, "engicrate_secure"),
        ["securecrate-scicrate-secure"] = new(StorageGroup.SecureCrate, "scicrate_secure"),
        ["securecrate-chemcrate-secure"] = new(StorageGroup.SecureCrate, "chemcrate_secure"),
        ["securecrate-hydro-secure"] = new(StorageGroup.SecureCrate, "hydro_secure"),
        ["securecrate-sec-gear"] = new(StorageGroup.SecureCrate, "sec_gear"),
        ["securecrate-weapon"] = new(StorageGroup.SecureCrate, "weapon"),
        ["securecrate-command"] = new(StorageGroup.SecureCrate, "command"),
        ["securecrate-privatecrate-secure"] = new(StorageGroup.SecureCrate, "privatecrate_secure"),
        ["locker-eng-tool"] = new(StorageGroup.Locker, "eng", "eng_tool"),
        ["locker-eng-rad"] = new(StorageGroup.Locker, "eng", "eng_rad"),
        ["locker-emergency"] = new(StorageGroup.Locker, "emergency"),
        ["locker-n2"] = new(StorageGroup.Locker, "n2"),
        ["locker-fire"] = new(StorageGroup.Locker, "fire"),
        ["locker-bomb"] = new(StorageGroup.Locker, "bomb"),
        ["locker-bio"] = new(StorageGroup.Locker, "bio"),
        ["locker-bio-viro"] = new(StorageGroup.Locker, "bio_viro"),
        ["locker-blue"] = new(StorageGroup.Locker, "generic", "blue"),
        ["locker-green"] = new(StorageGroup.Locker, "generic", "green"),
        ["locker-red"] = new(StorageGroup.Locker, "generic", "red"),
        ["securelocker-secure"] = new(StorageGroup.SecureLocker, "secure"),
        ["securelocker-tac"] = new(StorageGroup.SecureLocker, "tac"),
        ["securelocker-sec"] = new(StorageGroup.SecureLocker, "sec"),
        ["securelocker-med-secure"] = new(StorageGroup.SecureLocker, "med_secure"),
        ["securelocker-eng-secure"] = new(StorageGroup.SecureLocker, "eng_secure"),
        ["securelocker-science"] = new(StorageGroup.SecureLocker, "science"),
        ["securelocker-cargo"] = new(StorageGroup.SecureLocker, "cargo"),
        ["securelocker-hydro"] = new(StorageGroup.SecureLocker, "hydro"),
        ["securelocker-atmos"] = new(StorageGroup.SecureLocker, "atmos"),
        ["securelocker-mining"] = new(StorageGroup.SecureLocker, "mining"),
        ["securelocker-cap"] = new(StorageGroup.SecureLocker, "cap"),
        ["securelocker-chemical"] = new(StorageGroup.SecureLocker, "med", "chemical"),
        ["securelocker-paramed"] = new(StorageGroup.SecureLocker, "paramed"),
        ["securelocker-qm"] = new(StorageGroup.SecureLocker, "qm"),
        ["securelocker-ce"] = new(StorageGroup.SecureLocker, "ce"),
        ["securelocker-warden"] = new(StorageGroup.SecureLocker, "warden"),
        ["wall-generic"] = new(StorageGroup.Wall, "generic"),
        ["wall-emergency"] = new(StorageGroup.Wall, "emergency"),
        ["wall-fire"] = new(StorageGroup.Wall, "fire"),
        ["wall-atmos"] = new(StorageGroup.Wall, "generic", "atmos"),
        ["wall-blue"] = new(StorageGroup.Wall, "generic", "blue"),
        ["wall-green"] = new(StorageGroup.Wall, "generic", "green"),
        ["wall-orange"] = new(StorageGroup.Wall, "generic", "orange"),
        ["wall-pink"] = new(StorageGroup.Wall, "generic", "pink"),
        ["wall-n2"] = new(StorageGroup.Wall, "n2"),
        ["wall-o2n2"] = new(StorageGroup.Wall, "o2n2"),
        ["securewall-med"] = new(StorageGroup.SecureWall, "med"),
        ["securewall-chem"] = new(StorageGroup.SecureWall, "med", "chem"),
        // Canister keys match the prototypes so the server can recognize the original finish.
        ["StorageCanister"] = new(StorageGroup.Canister, "storage"),
        ["AirCanister"] = new(StorageGroup.Canister, "air"),
        ["OxygenCanister"] = new(StorageGroup.Canister, "oxygen"),
        ["LiquidOxygenCanister"] = new(StorageGroup.Canister, "oxygen_liquid"),
        ["NitrogenCanister"] = new(StorageGroup.Canister, "nitrogen"),
        ["LiquidNitrogenCanister"] = new(StorageGroup.Canister, "nitrogen_liquid"),
        ["CarbonDioxideCanister"] = new(StorageGroup.Canister, "carbon"),
        ["LiquidCarbonDioxideCanister"] = new(StorageGroup.Canister, "carbon_liquid"),
        ["PlasmaCanister"] = new(StorageGroup.Canister, "plasma"),
        ["TritiumCanister"] = new(StorageGroup.Canister, "tritium"),
        ["WaterVaporCanister"] = new(StorageGroup.Canister, "water_vapor"),
        ["AmmoniaCanister"] = new(StorageGroup.Canister, "ammonia"),
        ["NitrousOxideCanister"] = new(StorageGroup.Canister, "nitrous_oxide"),
        ["FrezonCanister"] = new(StorageGroup.Canister, "frezon"),
        ["BZCanister"] = new(StorageGroup.Canister, "mono_bz"),
        ["HealiumCanister"] = new(StorageGroup.Canister, "mono_healium"),
        ["NitriumCanister"] = new(StorageGroup.Canister, "mono_nitrium"),
        ["PluoxiumCanister"] = new(StorageGroup.Canister, "mono_pluoxium"),
    };
}
