using System.Numerics;
using System.Runtime.CompilerServices;

internal enum Strategy { Sum, Maximum, CountAbove }
internal interface IRule<T, R>
{
    static abstract int Project(T item);
    static abstract R Read(long state);
    static abstract Strategy Mode { get; }
}

internal struct Work
{
    public int Compared, Nodes;
    public long Evaluations;
    public bool Rebuilt;
}

// A value plus an optional immutable bit index. No parent snapshot or event log.
// The input is an existing Shared<T> from #292, with up to 32 elements per leaf.
internal readonly struct Snapshot<T, R, Q> where T : struct where Q : struct, IRule<T, R>
{
    private readonly Shared<T> rows;
    private readonly Array? choices;
    private readonly long state;
    private readonly int budget;
    public R Value => rows == null ? throw new InvalidOperationException("Capture first.") : Q.Read(state);
    public static int BaseBytes => Unsafe.SizeOf<Snapshot<T, R, Q>>();
    public int Bytes => BaseBytes + (choices is byte[][] ? SplitBytes(Layout.For(rows.Count, budget).Length)
        : ArrayBytes(choices?.Length ?? 0));
    public string Plan => Q.Mode != Strategy.Maximum ? Q.Mode.ToString() :
        choices == null ? "maximum only" : Layout.For(rows.Count, budget).Local ? "bits + offsets" : "bits";

    private Snapshot(Shared<T> data, int bytes, long value, Array? bits)
        => (rows, budget, state, choices) = (data, bytes, value, bits);

    // .NET 10 x64, measured array allocation. Treat the budget as a cap on live
    // state for one snapshot, not on input rows, stack or temporary allocations.
    private static int ArrayBytes(int length) => length == 0 ? 0 : 24 + ((length + 7) & ~7);
    private const int Chunk = 1024;
    private static int SplitBytes(int length)
    {
        int blocks = (length + Chunk - 1) / Chunk;
        return ArrayBytes(blocks * 8) + (blocks - 1) * ArrayBytes(Chunk) + ArrayBytes(length - (blocks - 1) * Chunk);
    }
    private static Array? Allocate(int bytes, int cap, bool flat)
    {
        if (bytes == 0) return null;
        if (flat || bytes <= Chunk || BaseBytes + SplitBytes(bytes) > cap) return new byte[bytes];
        var parts = new byte[(bytes + Chunk - 1) / Chunk][];
        for (int i = 0; i < parts.Length; i++) parts[i] = new byte[Math.Min(bytes - i * Chunk, Chunk)];
        return parts;
    }
    private static int Pages(int n) => (n - 1) / 32 + 1;
    private readonly record struct Layout(int Depth, int Length, int Leaves, bool Local)
    {
        public static Layout For(int n, int budget)
        {
            int pages = Pages(n);
            int full = BitOperations.Log2(BitOperations.RoundUpToPowerOf2((uint)pages));
            // Each inner node stores which child won. At higher budgets add the
            // winning offset in each 32-element page. No row identifiers needed.
            int packed = (pages * 6 - 1 + 7) / 8;
            if (BaseBytes + ArrayBytes(packed) <= budget) return new(full, packed, pages, true);
            for (int depth = full; depth >= 2; depth--)
            {
                int leaves = Math.Min(1 << depth, pages);
                int bytes = (leaves - 1 + 7) / 8;
                if (BaseBytes + ArrayBytes(bytes) <= budget) return new(depth, bytes, leaves, false);
            }
            return default;
        }
    }

    public static Snapshot<T, R, Q> Start(Shared<T> input, int bytes)
        => Build(input, bytes, out _);

    // Experimental control: store a contiguous array and clone it on every edit.
    internal static Snapshot<T, R, Q> Flat(Shared<T> input, int bytes) => Build(input, bytes, out _, true);
    internal Snapshot<T, R, Q> CloneAndUpdate(Shared<T> next) => UpdateCore(next, out _, true);

    private static Snapshot<T, R, Q> Build(Shared<T> input, int bytes, out Work work, bool flat = false)
    {
        ArgumentNullException.ThrowIfNull(input, "source");
        ArgumentOutOfRangeException.ThrowIfLessThan(bytes, BaseBytes);
        if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("x64 experiment");
        if (input.Count == 0 && Q.Mode != Strategy.Sum) throw new InvalidOperationException("Sequence contains no elements");
        Layout plan = Q.Mode == Strategy.Maximum ? Layout.For(input.Count, bytes) : default;
        var bits = Allocate(plan.Length, bytes, flat);
        var pass = new Pass(plan, bits);
        long result = Q.Mode == Strategy.Maximum ? pass.Play(input.Root, null, plan.Depth, 0, 0) :
            pass.Reduce(input.Root);
        work = pass.Work;
        work.Rebuilt = true;
        return new(input, bytes, result, bits);
    }

    public Snapshot<T, R, Q> Update(Shared<T> next, out Work work) => UpdateCore(next, out work);
    public Snapshot<T, R, Q> Update(Shared<T> next) => Update(next, out _);
    private Snapshot<T, R, Q> UpdateCore(Shared<T> next, out Work work, bool clone = false)
    {
        ArgumentNullException.ThrowIfNull(next, "source");
        if (rows == null) throw new InvalidOperationException("Capture first.");
        if (rows.Count != next.Count)
            return Build(next, budget, out work, clone);
        work = default;
        if (ReferenceEquals(rows.Root, next.Root)) return this;
        if (choices != null)
        {
            var layout = Layout.For(next.Count, budget);
            var tournament = choices is byte[] && clone
                ? new Pass(layout, (byte[])choices.Clone())
                : new Pass(layout, choices, choices);
            int max = tournament.Play(next.Root, rows.Root, layout.Depth, 0, 0);
            work = tournament.Work;
            return new(next, budget, max, tournament.Bits);
        }

        var pass = new Pass(default, null) { State = state, Best = int.MinValue };
        pass.Delta(rows.Root, next.Root);
        long result = pass.State;
        if (Q.Mode == Strategy.Maximum)
        {
            // Without a witness, losing the maximum may require a full scan.
            if (pass.Removed && pass.Best < state)
            {
                pass.Work.Rebuilt = true;
                result = pass.Play(next.Root, null, 0, 0, 0);
            }
            else result = Math.Max(pass.Best, state);
        }
        work = pass.Work;
        return new(next, budget, result, null);
    }

    private struct Pass(Layout layout, Array? initial, Array? previous = null)
    {
        public Array? Bits = initial;
        public Work Work;
        public long State;
        public int Best;
        public bool Removed;
        private int Eval(T x) { Work.Evaluations++; return Q.Project(x); }

        public long Reduce(Shared<T>.Node node)
        {
            Work.Nodes++;
            if (node is Shared<T>.Branch b) return Reduce(b.Left) + Reduce(b.Right);
            var page = (Shared<T>.Page)node;
            long result = 0;
            for (int i = 0; i < node.Count; i++) result += Eval(page[i]);
            return result;
        }

        public void Delta(Shared<T>.Node old, Shared<T>.Node next)
        {
            if (ReferenceEquals(old, next)) return;
            Work.Nodes++;
            if (old is Shared<T>.Branch a)
            {
                var b = (Shared<T>.Branch)next;
                Delta(a.Left, b.Left);
                Delta(a.Right, b.Right);
                return;
            }
            var p = (Shared<T>.Page)old;
            var q = (Shared<T>.Page)next;
            int edit = p.SingleEdit(q);
            for (int i = edit < 0 ? 0 : edit; i < (edit < 0 ? p.Count : edit + 1); i++)
            {
                Work.Compared++;
                int x = Eval(p[i]), y = Eval(q[i]);
                if (Q.Mode == Strategy.Maximum)
                {
                    Removed |= x == State && y < x;
                    Best = Math.Max(Best, y);
                }
                else State += (long)y - x;
            }
        }

        private byte Read(int offset) => Bits is byte[] flat ? flat[offset] :
            ((byte[][])Bits!)[offset / Chunk][offset % Chunk];
        private bool Right(int k) => (Read(k >> 3) & (1 << (k & 7))) != 0;

        // Publishing a snapshot never modifies any earlier version. Copy the
        // directory and individual pages only on their first changed bit.
        private void Set(int k, bool right)
        {
            int offset = k >> 3;
            int mask = 1 << (k & 7);
            int b = Read(offset);
            if (((b & mask) != 0) == right) return;
            byte updated = (byte)(right ? b | mask : b & ~mask);
            if (ReferenceEquals(previous, Bits)) Bits = (Array)Bits!.Clone();
            if (Bits is byte[] flat) flat[offset] = updated;
            else
            {
                var pages = (byte[][])Bits!;
                int page = offset / Chunk;
                if (previous is byte[][] old && ReferenceEquals(pages[page], old[page]))
                    pages[page] = (byte[])pages[page].Clone();
                pages[page][offset % Chunk] = updated;
            }
        }

        // Preorder slots, left subtree with L leaves occupies L-1 bits.
        // Only unshared branches play again. An old sibling's candidate can
        // be read by following its winner path, even after many edits.
        public int Play(Shared<T>.Node node, Shared<T>.Node? old, int depth, int slot, int page)
        {
            Work.Nodes++;
            bool keep = ReferenceEquals(node, old);
            if (node is Shared<T>.Branch b)
            {
                if (depth == 0)
                    return Math.Max(Play(b.Left, null, 0, 0, 0), Play(b.Right, null, 0, 0, 0));
                var prior = old as Shared<T>.Branch;
                int mid = Pages(b.Left.Count);
                int next = slot + Math.Min(1 << (depth - 1), mid);
                if (keep)
                    return Right(slot) ? Play(b.Right, b.Right, depth - 1, next, page + mid)
                        : Play(b.Left, b.Left, depth - 1, slot + 1, page);
                int x = Play(b.Left, prior?.Left, depth - 1, slot + 1, page);
                int y = Play(b.Right, prior?.Right, depth - 1, next, page + mid);
                Set(slot, x < y);
                return Math.Max(x, y);
            }
            var leaf = (Shared<T>.Page)node;
            int first = layout.Leaves - 1 + 5 * page;
            int index = 0;
            if (layout.Local && keep)
            {
                for (int i = 0; i < 5; i++) if (Right(first + i)) index |= 1 << i;
                return Eval(leaf[index]);
            }
            int best = int.MinValue;
            for (int i = 0; i < leaf.Count; i++)
            {
                int v = Eval(leaf[i]);
                if (v > best) { index = i; best = v; }
            }
            if (layout.Local)
                for (int i = 0; i < 5; i++) Set(first + i, (index & (1 << i)) != 0);
            return best;
        }
    }
}
