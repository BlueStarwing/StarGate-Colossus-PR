namespace Content.Server._SCM.Fluids;

/// <summary>
/// One entry per puddle, ordered by the earlier of its two independent deadlines.
/// The reverse index lets a refill, pause or deletion update it without leaving stale work.
/// </summary>
internal sealed class PuddleSchedule
{
    internal readonly record struct Deadlines(TimeSpan? Water, TimeSpan? Residue)
    {
        public TimeSpan First => Water is { } water && (Residue is null || water < Residue)
            ? water
            : Residue!.Value;

        // A mixed puddle can need two distinct visits within one second.
        public bool Staggered => Water is { } water && Residue is { } residue && water != residue &&
                                 (water - residue).Duration() < TimeSpan.FromSeconds(1);
    }

    private readonly record struct Entry(EntityUid Uid, Deadlines Times)
    {
        public TimeSpan Due { get; } = Times.First;

        public bool EarlierThan(in Entry other) =>
            Due < other.Due || Due == other.Due && Uid.CompareTo(other.Uid) < 0;
    }

    // Indexed min-heap. Moving a deadline reuses its slot instead of allocating a tree node per dose.
    private const int Arity = 4;
    private readonly Dictionary<EntityUid, int> _entries = new();
    private readonly List<Entry> _ordered = new();
    private int _staggered;
    private int _batch;
    private TimeSpan _batchEnd;

    public void Set(EntityUid uid, TimeSpan? water, TimeSpan? residue)
    {
        var times = new Deadlines(water, residue);
        if (times == default)
        {
            Remove(uid);
            return;
        }

        if (_entries.TryGetValue(uid, out var index))
        {
            var old = _ordered[index].Times;
            if (old == times)
                return;

            if (old.Staggered)
                _staggered--;
        }
        else
        {
            index = _ordered.Count;
            _ordered.Add(default);
        }

        if (times.Staggered)
            _staggered++;

        Place(index, new Entry(uid, times));
    }

    public void Remove(EntityUid uid)
    {
        if (!_entries.Remove(uid, out var index))
            return;

        if (_ordered[index].Times.Staggered)
            _staggered--;

        var last = _ordered[^1];
        _ordered.RemoveAt(_ordered.Count - 1);
        if (index < _ordered.Count)
            Place(index, last);
    }

    private void Place(int index, in Entry item)
    {
        while (index > 0)
        {
            var parent = (index - 1) / Arity;
            if (!item.EarlierThan(_ordered[parent]))
                break;

            Move(index, _ordered[parent]);
            index = parent;
        }

        while (Arity * index + 1 < _ordered.Count)
        {
            var child = Arity * index + 1;
            var end = Math.Min(child + Arity, _ordered.Count);
            for (var i = child + 1; i < end; i++)
            {
                if (_ordered[i].EarlierThan(_ordered[child]))
                    child = i;
            }

            if (!_ordered[child].EarlierThan(item))
                break;

            Move(index, _ordered[child]);
            index = child;
        }

        Move(index, item);
    }

    private void Move(int index, in Entry item)
    {
        _ordered[index] = item;
        _entries[item.Uid] = index;
    }

    public int Budget(TimeSpan now, int tickRate)
    {
        if (_ordered.Count == 0)
            return 0;

        var first = _ordered[0];
        if (first.Due > now)
            return 0;

        // Keep the initial batch size as a wave drains. Both processes share this budget.
        // Small water spills should keep their phase. Larger ones also spawn and remove sparkles.
        var minimum = first.Times.Water <= now ? 64 : 16;
        var size = (_entries.Count + _staggered + tickRate - 1) / tickRate;
        if (now >= _batchEnd || size > _batch)
        {
            _batch = size;
            _batchEnd = now + TimeSpan.FromSeconds(1);
        }

        return Math.Max(minimum, _batch);
    }

    public bool TryTake(TimeSpan now, out EntityUid uid, out Deadlines times)
    {
        uid = default;
        times = default;
        if (_ordered.Count == 0 || _ordered[0].Due > now)
            return false;

        var first = _ordered[0];
        uid = first.Uid;
        times = first.Times;
        Remove(uid);
        return true;
    }
}
