using Content.Shared.Stacks;
using Robust.Shared.Prototypes;

namespace Content.Shared._SCM.Materials;

/// <summary>One successful automatic deposit. The item itself can already have been deleted.</summary>
[ByRefEvent]
public readonly record struct SiloMagnetDepositEvent(ProtoId<StackPrototype>? Stack, string? ItemName, int Count);
