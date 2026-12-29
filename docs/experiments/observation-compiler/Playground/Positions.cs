using System.Numerics;

// A page is a bit matrix. Each ulong stores one bit across 64 consecutive rows.
// Separate planes store predicates directly. Shared planes store a projection's rank.
internal sealed class PositionPlan
{
    private readonly int selected;
    private readonly int[] values;
    private readonly Dictionary<int, int> ranks;
    private readonly int[] planes;
    internal bool Shared { get; }
    internal bool TrackGroups { get; }
    public int Classes => values.Length;
    public int BitsPerRow => planes.Length;

    public PositionPlan(int[] signatures, int[] first, bool share, bool trackGroups = false)
    {
        if (signatures.Length == 0) throw new ArgumentException("Empty domain.", nameof(signatures));
        foreach (int condition in first)
        {
            if ((uint)condition >= 16) throw new ArgumentOutOfRangeException(nameof(first));
            selected |= 1 << condition;
        }
        // Stable group order also breaks equal-cost probe ties identically across domains.
        values = signatures.Select(m => m & selected).Distinct().Order().ToArray();
        ranks = Enumerable.Range(0, Classes).ToDictionary(i => values[i]);
        if (trackGroups && Classes > 8) throw new NotSupportedException("Probe requires <= 8 groups.");
        TrackGroups = trackGroups;
        Shared = share;
        planes = share
            ? Enumerable.Range(0, 32 - int.LeadingZeroCount(Classes - 1)).Select(i => 1 << i).ToArray()
            : first.Distinct().Select(i => 1 << i).ToArray();
    }

    internal int Group(int mask) => ranks[mask & selected];
    internal int Projection(int group) => values[group];

    // Count each projected row type 64 rows at a time, without reading the originals.
    internal void Accumulate(ulong[] page, int size, Span<int> frequencies)
    {
        if (planes.Length == 0) { frequencies[0] += size; return; }
        ulong live = size == 64 ? ulong.MaxValue : (1UL << size) - 1;
        for (int group = 0; group < Classes; group++)
        {
            ulong hits = live;
            int code = Shared ? group : values[group];
            for (int j = 0; j < planes.Length && hits != 0; j++)
                hits &= (code & planes[j]) != 0 ? page[j] : ~page[j];
            frequencies[group] += BitOperations.PopCount(hits);
        }
    }

    public Positions Build(ReadOnlySpan<int> masks) => new(this, masks);

    internal int Project(int mask)
    {
        int projection = mask & selected;
        return ranks.ContainsKey(projection) ? projection : throw new ArgumentException("Unknown projection.", nameof(mask));
    }

    internal int Column(int condition)
    {
        if ((uint)condition >= 16 || (selected & (1 << condition)) == 0)
            throw new ArgumentOutOfRangeException(nameof(condition));
        return Shared ? -1 : Array.IndexOf(planes, 1 << condition);
    }

    internal void Write(ulong[] page, int offset, int projection)
    {
        int code = Shared ? ranks[projection] : projection;
        ulong bit = 1UL << offset;
        for (int i = 0; i < planes.Length; i++)
            page[i] = (code & planes[i]) != 0 ? page[i] | bit : page[i] & ~bit;
    }

    internal int Read(ulong[] page, int offset)
    {
        int code = 0;
        for (int i = 0; i < planes.Length; i++)
            if ((page[i] & (1UL << offset)) != 0) code |= planes[i];
        return Shared ? values[code] : code;
    }

    internal int Union(ulong[] page, int length)
    {
        int any = 0;
        if (Shared)
        {
            for (int i = 0; i < length && any != selected; i++) any |= Read(page, i);
        }
        else
        {
            for (int i = 0; i < page.Length; i++) if (page[i] != 0) any |= planes[i];
        }
        return any;
    }
}

internal sealed class Positions
{
    private readonly PositionPlan plan;
    private readonly Positions? left, right;
    private readonly ulong[]? page;
    private readonly int length, any;
    private readonly int present;
    private int GroupFlag(int value) => plan.TrackGroups ? 1 << plan.Group(value) : 0;
    // Sum of packed page words (including tail padding) and one int OR per node.
    public long PayloadBytes { get; }

    internal Positions(PositionPlan plan, ReadOnlySpan<int> masks)
    {
        this.plan = plan;
        length = masks.Length;
        if (length <= 64 || plan.BitsPerRow == 0)
        {
            page = length == 0 || plan.BitsPerRow == 0 ? [] : new ulong[plan.BitsPerRow];
            for (int i = 0; i < length; i++)
            {
                int value = plan.Project(masks[i]);
                plan.Write(page, i, value);
                any |= value;
                present |= GroupFlag(value);
            }
            PayloadBytes = (plan.TrackGroups ? 8 : 4) + sizeof(ulong) * page.Length;
            return;
        }
        int cut = ((length - 1) / 64 + 1) / 2 * 64;
        left = new(plan, masks[..cut]);
        right = new(plan, masks[cut..]);
        any = left.any | right.any;
        present = left.present | right.present;
        PayloadBytes = (plan.TrackGroups ? 8 : 4) + left.PayloadBytes + right.PayloadBytes;
    }

    private Positions(Positions original, Positions? left, Positions? right, ulong[]? page)
    {
        (plan, length, PayloadBytes) = (original.plan, original.length, original.PayloadBytes);
        (this.left, this.right, this.page) = (left, right, page);
        any = page == null ? left!.any | right!.any : plan.Union(page, length);
        if (page == null) present = left!.present | right!.present;
        else if (plan.TrackGroups)
            for (int i = 0; i < length; i++) present |= GroupFlag(plan.Read(page, i));
    }

    public Positions Set(int index, int mask)
    {
        if ((uint)index >= length) throw new ArgumentOutOfRangeException(nameof(index));
        if (page != null)
        {
            int value = plan.Project(mask);
            if (plan.Read(page, index) == value) return this;
            var copy = (ulong[])page.Clone();
            plan.Write(copy, index, value);
            return new(this, null, null, copy);
        }
        if (index < left!.length)
        {
            var next = left.Set(index, mask);
            return next == left ? this : new(this, next, right, null);
        }
        var updated = right!.Set(index - left.length, mask);
        return updated == right ? this : new(this, left, updated, null);
    }

    // The callback returns true once the requested observation is known.
    internal bool VisitUntil(int groups, int start, Func<int, bool> done, ref int visits)
    {
        if (!plan.TrackGroups) throw new InvalidOperationException("No group index.");
        visits++;
        if ((present & groups) == 0) return false;
        if (page == null)
            return left!.VisitUntil(groups, start, done, ref visits) ||
                right!.VisitUntil(groups, start + left.length, done, ref visits);
        for (int i = 0; i < length; i++)
            if ((GroupFlag(plan.Read(page, i)) & groups) != 0 && done(i + start)) return true;
        return false;
    }

    internal void Histogram(Span<int> frequencies)
    {
        if (page != null) plan.Accumulate(page, length, frequencies);
        else { left!.Histogram(frequencies); right!.Histogram(frequencies); }
    }

    public int First(int condition)
    {
        int column = plan.Column(condition);
        int flag = 1 << condition;
        if ((any & flag) == 0) return -1;
        int start = 0;
        var node = this;
        while (node.page == null)
        {
            if ((node.left!.any & flag) != 0) node = node.left;
            else { start += node.left.length; node = node.right!; }
        }
        if (!plan.Shared) return start + BitOperations.TrailingZeroCount(node.page[column]);
        for (int i = 0; i < node.length; i++)
            if ((plan.Read(node.page, i) & flag) != 0) return start + i;
        throw new InvalidOperationException("Missing match in a nonempty page.");
    }
}
