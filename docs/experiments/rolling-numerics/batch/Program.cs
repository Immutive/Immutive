using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Immutive.ValueCollections;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const int N = 8192;
int pass = int.Parse(args[0]);
foreach (int width in new[] { 16, 512, 4096 })
foreach (int stride in new[] { 1, 64 })
{
    int[] data = Enumerable.Range(-width, width).ToArray();
    Action[] tests =
    [
        () => Measure("copy", () => (int[])data.Clone(),
            (a, i, x) => { a[i] = x; return a; }, a => (int[])a.Clone()),
        () => Measure("standard", () => data.ToImmutableList(),
            (a, i, x) => a.SetItem(i, x), a => a),
        () => Measure("value", () => new ValueList<int>(data),
            (a, i, x) => a.SetItem(i, x), a => a),
        () => Measure("standard-builder", () => data.ToImmutableList().ToBuilder(),
            (a, i, x) => { a[i] = x; return a; }, a => a.ToImmutable()),
        () => Measure("value-builder", () => new ValueListBuilder<int>(data, ValueListStorage.Persistent),
            (a, i, x) => { a[i] = x; return a; }, a => a.ToValueList())
    ];
    for (int k = 0; k < tests.Length; ++k)
        tests[(k + pass) % tests.Length]();

    void Measure<T, TRoot>(string name, Func<T> create, Func<T, int, int, T> edit,
        Func<T, TRoot> capture) where TRoot : IReadOnlyList<int>
    {
        var roots = new (TRoot Root, int Position)[N / stride];
        T window = create();
        for (int i = 0; i < 128; i++)
        {
            window = edit(window, i % width, i);
            if (capture(window)[i % width] != i) throw new Exception("warmup");
        }
        // Begin every measurement with fresh input and an already frozen
        // initial snapshot. Keep that snapshot alive across both collections.
        window = create();
        TRoot original = capture(window);
        long live = GC.GetTotalMemory(true);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < N; i++)
        {
            window = edit(window, i % width, i);
            if ((i + 1) % stride == 0)
                roots[i / stride] = (capture(window), (i + 1) % width);
        }
        long ticks = Stopwatch.GetTimestamp() - start;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        live = GC.GetTotalMemory(true) - live;
        GC.KeepAlive(window);

        // Check every slot in every saved snapshot after all later writes.
        // Walk in physical order to avoid one tree lookup per historical item.
        for (int j = -1; j < roots.Length; j++)
        {
            var (root, pos) = j < 0 ? (original, 0) : roots[j];
            int end = (j + 1) * stride;
            if (pos != end % width || root.Count != width) throw new Exception("shape");
            int index = 0;
            foreach (int x in root)
            {
                int logical = (index++ + width - pos) % width;
                if (x != end - width + logical)
                    throw new Exception($"{name} snapshot {j}, slot {index - 1}");
            }
            if (index != width) throw new Exception("enumeration length");
        }
        foreach (int j in new[] { 0, roots.Length / 2, roots.Length - 1 })
        {
            var (root, pos) = roots[j];
            var restored = new TickWindow(width);
            for (int i = 0; i < width; ++i) restored.Push(root[(pos + i) % width]);
            int high = (j + 1) * stride;
            int low = high - width + 1;
            if (restored.Push(high) != ((low + high) * 0.5, (double)width * (width + 1) / 12, low, high))
                throw new Exception($"{name} replay {j}");
        }
        GC.KeepAlive(roots);
        Console.WriteLine($"{pass},{name},{width},{stride},{N},{roots.Length},{ticks * 1e9 / Stopwatch.Frequency / N:F3},{allocated},{live}");
    }
}
