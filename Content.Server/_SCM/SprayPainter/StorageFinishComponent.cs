namespace Content.Server._SCM.SprayPainter;

/// <summary>Save the finish independently of temporary storage and lock visuals.</summary>
[RegisterComponent]
public sealed partial class StorageFinishComponent : Component
{
    [DataField] public string Finish = string.Empty;
    [DataField] public Color Tint = Color.White;
}
