using System.Runtime.CompilerServices;
using Interning;

internal static partial class Checks
{
    abstract class Input(int id, int size)
    {
        readonly byte[] storage = new byte[size];
        public int Id => id;
        public int Size => storage.Length;
        public override int GetHashCode() => Id;
        public override bool Equals(object? obj) => obj is Input k && k.Id == Id && k.Size == Size;
    }

    sealed class Plain(int id, int size) : Input(id, size);
    sealed class Inline(int id, int size) : Input(id, size)
    {
        public Payload? Cached;
    }

    sealed class Payload(Input input, int size)
    {
        readonly byte[] storage = new byte[size];
        public Input Input => input;
        public int Size => storage.Length;
    }

    readonly record struct InternKey(Plain Item) : IKey<Plain>
    {
        public int Hash => Item.Id >> 2; // Four-way collisions
        public bool Matches(Plain candidate) => Item.Equals(candidate);
        public Plain Build() => Item;
    }

    static Plain Canonicalize(InterningContext pool, Plain input)
        => pool.GetOrAdd<Plain, InternKey>(new(input));

    static Func<Input,Payload> MakeReader(string kind, int bytes)
    {
        Payload Compute(Input k) => new(k, bytes);
        switch (kind)
        {
            case "none": return Compute;
            case "field": return k => ((Inline)k).Cached ??= Compute(k);
            case "fifo128": return ByValue<Input,Payload>(Compute, capacity: 128);
            case "memo": return Memoization.ByIdentity<Input,Payload>(Compute).Get;
            case "cwt":
                var table = new ConditionalWeakTable<Input, Payload>();
                ConditionalWeakTable<Input,Payload>.CreateValueCallback make = Compute;
                return k => table.GetValue(k, make);
            case "lazy":
                var lazy = new ConditionalWeakTable<Input, Lazy<Payload>>();
                ConditionalWeakTable<Input,Lazy<Payload>>.CreateValueCallback defer =
                    k => new Lazy<Payload>(() => Compute(k));
                return k => lazy.GetValue(k, defer).Value;
            case "strong":
            case "weak":
                var pool = kind == "weak" ? InterningContext.CreateWeak() : InterningContext.CreateStrong();
                var memo = Memoization.ByIdentity<Input, Payload>(Compute);
                return k => memo.Get(Canonicalize(pool, (Plain)k));
            default: throw new ArgumentException(kind);
        }
    }

    static long Live()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(false);
    }

    readonly record struct Sample(long Input, long Filled, long Allocated, int Gen0, int Gen1, int Gen2);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Sample Fill(string kind, Func<Input,Payload> read, int count, int keyBytes, int resultBytes)
    {
        var keys = new Input[count];
        for (int i = 0; i < count; i++)
            keys[i] = kind == "field" ? new Inline(i, keyBytes) : new Plain(i, keyBytes);

        long input = Live();
        int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var key in keys)
        {
            var value = read(key);
            Check(value.Size == resultBytes && value.Input.Id == key.Id && value.Input.Size == keyBytes);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        int d0 = GC.CollectionCount(0) - g0, d1 = GC.CollectionCount(1) - g1, d2 = GC.CollectionCount(2) - g2;
        long filled = Live();
        GC.KeepAlive(keys);
        return new(input, filled, allocated, d0, d1, d2);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Measure(string kind, int trial, int count, int kb, int vb)
    {
        // A dead table can still hold dependent handles through the first finalizer pass.
        // Settle the previous trial before taking the baseline (see discard probes).
        Live();
        Live();
        long start = Live();
        var read = MakeReader(kind, vb);
        var sample = Fill(kind, read, count, kb, vb);
        long idle = Live();
        GC.KeepAlive(read);
        if (trial == 0) return;
        Console.WriteLine($"{Environment.Version},{trial},{kind},{count},{kb},{vb}," +
            $"{sample.Input-start},{sample.Filled-start},{idle-start}," +
            $"{sample.Allocated},{sample.Gen0},{sample.Gen1},{sample.Gen2}");
    }

    static void Heap()
    {
        Console.WriteLine("runtime,trial,kind,keys,keyBytes,resultBytes,inputsB,filledB,idleB,fillAllocB,g0,g1,g2");
        string[] kinds = ["none", "field", "fifo128", "memo", "cwt", "lazy", "strong", "weak"];
        foreach (string kind in kinds) Measure(kind, 0, 128, 16, 16);
        for (int trial = 1; trial <= 5; trial++)
            foreach (var (count, kb, vb) in new[] { (1, 16, 16), (4096, 16, 16), (4096, 1024, 16),
                (4096, 16, 4096), (32768, 16, 16) })
                foreach (string kind in trial % 2 == 0 ? kinds.Reverse() : kinds)
                    Measure(kind, trial, count, kb, vb);
    }
}
