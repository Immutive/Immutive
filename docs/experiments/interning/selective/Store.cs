using System.Threading;
using Interning;

namespace Selective;

internal enum Policy { Copy, Strong, Weak, Bcl, Size, Repeat, Adaptive, Bounded }
internal enum IndexKind { Sample, Full, Constant }

// One store per batch. Strong and Weak use the unmodified strict context.
// Bcl, Size, Repeat and Adaptive use the same type-specific .NET 10 table.
internal sealed class Store
{
    private readonly Policy policy;
    private readonly int minimum;
    private readonly IndexKind index;
    private readonly InterningContext? context;
    private readonly Lock gate = new();
    private HashSet<Slot>? table;
    private AdmissionWindow? window;
    private Asset?[][]? cache;
    private int occupied;

    internal Store(Policy policy, int minimum = 0, IndexKind index = IndexKind.Sample)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(minimum);
        this.policy = policy;
        this.index = index;
        this.minimum = policy is Policy.Size or Policy.Repeat or Policy.Adaptive or Policy.Bounded ? minimum : 0;
        context = policy switch
        {
            Policy.Strong => InterningContext.CreateStrong(),
            Policy.Weak => InterningContext.CreateWeak(),
            _ => null
        };
    }

    // Read only after the writers finish.
    internal int Count => context?.Inspect<Asset>().Entries ?? table?.Count ?? occupied;

    internal Asset Read(Header header, ReadOnlySpan<byte> data)
    {
        if (policy == Policy.Copy || data.Length < minimum) return new(header, data);
        int hash = header.Fingerprint(data, index);
        var key = new Query(header, data, hash);
        if (context != null) return context.GetOrAdd<Asset, Query>(key);
        lock (gate)
        {
            if (policy is Policy.Repeat or Policy.Adaptive or Policy.Bounded)
            {
                window ??= new AdmissionWindow(policy != Policy.Repeat);
                // A displaced fingerprint can skip an existing representative.
                // This is allowed only for best-effort sharing.
                if (!window.Accept(data.Length, hash)) return key.Build();
                if (policy == Policy.Bounded)
                {
                    // At most one exact comparison per admission. A displaced value
                    // can still be live, so this store cannot support strict identity.
                    cache ??= new Asset?[AdmissionWindow.BandCount][];
                    var cells = cache[AdmissionWindow.Group(data.Length)] ??= new Asset?[AdmissionWindow.Width];
                    ref Asset? cell = ref cells[AdmissionWindow.Position(hash)];
                    if (cell is null) occupied++;
                    else if (key.Matches(cell)) return cell;
                    return cell = key.Build();
                }
            }
            table ??= new(ExactComparer.Instance);
            if (table.GetAlternateLookup<Query>().TryGetValue(key, out var hit)) return hit.Value;
            var value = key.Build();
            table.Add(new Slot(hash, value));
            return value;
        }
    }

    // Keep the table's hash outside the model. HashSet.Add reuses the borrowed key's hash.
    private readonly record struct Slot(int Hash, Asset Value);
    private sealed class ExactComparer : IEqualityComparer<Slot>, IAlternateEqualityComparer<Query, Slot>
    {
        internal static readonly ExactComparer Instance = new();
        public int GetHashCode(Slot s) => s.Hash;
        public int GetHashCode(Query q) => q.Hash;
        public bool Equals(Slot a, Slot b) => a.Value.SameValue(b.Value);
        public bool Equals(Query q, Slot s) => q.Matches(s.Value);
        public Slot Create(Query q) => new(q.Hash, q.Build());
    }
}

// Bounded hints, no payload references. The next 64 calls in a band can admit
// first sightings when at least 8 out of 64 fingerprints recently recurred.
internal sealed class AdmissionWindow(bool adaptive = true)
{
    internal const int BandCount = 6;
    internal const int Width = 1024;
    private readonly Band?[] bands = new Band[BandCount];
    internal static int Group(int bytes) =>
        bytes switch { < 256 => 0, < 1024 => 1, < 4096 => 2, < 16384 => 3, < 65536 => 4, _ => 5 };
    internal static int Position(int hash) => hash & (Width - 1);

    internal bool Accept(int bytes, int hash)
    {
        int i = Group(bytes);
        var band = bands[i] ??= new Band();
        int slot = Position(hash);
        ulong stamp = ((ulong)(bytes + 1L) << 32) | (uint)hash;
        bool repeat = band.Seen[slot] == stamp;
        band.Seen[slot] = stamp;
        bool admit = repeat || band.Eager;
        if (adaptive)
        {
            if (repeat) band.Repeats++;
            if (++band.Calls == 64)
            {
                band.Eager = band.Repeats >= 8;
                band.Calls = band.Repeats = 0;
            }
        }
        return admit;
    }

    private sealed class Band
    {
        internal readonly ulong[] Seen = new ulong[Width];
        internal int Calls, Repeats;
        internal bool Eager;
    }
}
