namespace Content.Shared.Nutrition;

/// <summary>
///     Raised directed at the consumer when attempting to ingest something.
/// </summary>
// SCM-start
public sealed class IngestionAttemptEvent : EntityEventArgs, ICancellableEvent
{
    public bool Cancelled { get; set; }
    public void Cancel() => Cancelled = true;
    public void Uncancel() => Cancelled = false;
    // SCM-end

    /// <summary>
    ///     The equipment that is blocking consumption. Should only be non-null if the event was canceled.
    /// </summary>
    public EntityUid? Blocker = null;
}

/// <summary>
/// Raised directed at the food after finishing eating a food before it's deleted.
/// Cancel this if you want to do something special before a food is deleted.
/// </summary>
// SCM-start
public sealed class BeforeFullyEatenEvent : EntityEventArgs, ICancellableEvent
{
    public bool Cancelled { get; set; }
    public void Cancel() => Cancelled = true;
    public void Uncancel() => Cancelled = false;
    // SCM-end

    /// <summary>
    /// The person that ate the food.
    /// </summary>
    public EntityUid User;
}

/// <summary>
/// Raised directed at the food after finishing eating it and before it's deleted.
/// </summary>
[ByRefEvent]
public readonly record struct AfterFullyEatenEvent(EntityUid User)
{
    /// <summary>
    /// The entity that ate the food.
    /// </summary>
    public readonly EntityUid User = User;
}

/// <summary>
/// Raised directed at the food being sliced before it's deleted.
/// Cancel this if you want to do something special before a food is deleted.
/// </summary>
// SCM-start
public sealed class BeforeFullySlicedEvent : EntityEventArgs, ICancellableEvent
{
    public bool Cancelled { get; set; }
    public void Cancel() => Cancelled = true;
    public void Uncancel() => Cancelled = false;
    // SCM-end

    /// <summary>
    /// The person slicing the food.
    /// </summary>
    public EntityUid User;
}
