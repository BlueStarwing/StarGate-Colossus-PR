using System.Linq; // SCM
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared.SprayPainter;

[Serializable, NetSerializable]
public enum SprayPainterUiKey
{
    Key,
}

// SCM-start
[Serializable, NetSerializable]
public enum SprayPainterSampleTarget : byte
{
    None,
    Pipes,
    Airlocks,
    Decals,
    Lockers,
    Crates,
    Canisters,
}

[Serializable, NetSerializable]
public sealed class SprayPainterRestoreMessage(SprayPainterSampleTarget target) : BoundUserInterfaceMessage
{
    public readonly SprayPainterSampleTarget Target = target;
}

[Serializable, NetSerializable]
public sealed class SprayPainterStorageMessage(SprayPainterSampleTarget mode, string? finish = null) : BoundUserInterfaceMessage
{
    public readonly SprayPainterSampleTarget Mode = mode;
    public readonly string? Finish = finish;
}

[Serializable, NetSerializable]
public sealed partial class SprayPainterStorageDoAfterEvent : DoAfterEvent
{
    [DataField] public string Finish;
    [DataField] public Color Tint;
    [DataField] public SprayPainterSampleTarget Mode;

    public SprayPainterStorageDoAfterEvent(SprayPainterSampleTarget mode, string finish, Color tint)
    {
        Mode = mode;
        Finish = finish;
        Tint = tint;
    }

    public override DoAfterEvent Clone() => this;
}

[Serializable, NetSerializable]
public sealed class SprayPainterSampleMessage(SprayPainterSampleTarget target) : BoundUserInterfaceMessage
{
    public readonly SprayPainterSampleTarget Target = target;
}

[Serializable, NetSerializable]
public sealed class SprayPainterVehicleColorMessage(string? hex) : BoundUserInterfaceMessage
{
    public readonly string? Hex = hex;

    public static bool TryParse(string hex, out Color color)
    {
        color = default;
        if (hex.Length == 7 && hex[0] == '#')
            hex = hex[1..];

        return hex.Length == 6 && hex.All(char.IsAsciiHexDigit)
            && Color.TryFromHex("#" + hex, out color);
    }
}
// SCM-end

[Serializable, NetSerializable]
public sealed class SprayPainterSpritePickedMessage : BoundUserInterfaceMessage
{
    public readonly int? Index; // SCM: null keeps the existing door style.

    public SprayPainterSpritePickedMessage(int? index) // SCM
    {
        Index = index;
    }
}

[Serializable, NetSerializable]
public sealed class SprayPainterColorPickedMessage : BoundUserInterfaceMessage
{
    public readonly string? Key;

    // SCM-start
    public readonly SprayPainterSampleTarget Target;

    public SprayPainterColorPickedMessage(string? key, SprayPainterSampleTarget target = SprayPainterSampleTarget.Pipes)
    {
        Key = key;
        Target = target;
    }
    // SCM-end
}

[Serializable, NetSerializable]
public sealed partial class SprayPainterDoorDoAfterEvent : DoAfterEvent
{
    /// <summary>
    /// Base RSI path to set for the door sprite.
    /// </summary>
    [DataField]
    public string? Sprite; // SCM: null changes only the tint.

    /// <summary>
    /// Department id to set for the door, if the style has one.
    /// </summary>
    [DataField]
    public string? Department;

    // SCM-start
    [DataField]
    public Color Tint;

    [DataField]
    public bool Restore;

    public SprayPainterDoorDoAfterEvent(string? sprite, string? department, Color tint, bool restore)
    {
        Restore = restore;
        Sprite = sprite;
        Department = department;
        Tint = tint;
    }
    // SCM-end

    public override DoAfterEvent Clone() => this;
}

[Serializable, NetSerializable]
public sealed partial class SprayPainterPipeDoAfterEvent : DoAfterEvent
{
    /// <summary>
    /// Color of the pipe to set.
    /// </summary>
    [DataField]
    public Color Color;

    public SprayPainterPipeDoAfterEvent(Color color)
    {
        Color = color;
    }

    public override DoAfterEvent Clone() => this;
}
