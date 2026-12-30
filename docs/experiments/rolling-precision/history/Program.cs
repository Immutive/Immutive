using Immutive.RollingStatistics;
using Immutive.ValueCollections;

foreach (var width in new[] { 3, 5 })
{
    Check<int>(width, [1, 2, 3, 4, -1, 0, int.MinValue, int.MaxValue, 8, 8, 9, -3, 5],
        () => new Int32Window(width).Push);
    Check<double>(width, [0.1, 0.2, 0.2, double.NaN, double.PositiveInfinity,
        double.NegativeInfinity, 1, 2, 3, 4, 5, double.Epsilon, -0.5],
        () => new DoubleWindow(width).Push);
}

static void Check<T>(int width, T[] samples, Func<Func<T, WindowStatistics>> newStream)
{
    var push = newStream();
    var live = new WindowStatistics[samples.Length];
    var edits = new ValueListBuilder<T>(new T[width], ValueListStorage.Persistent);
    var ring = new ValueList<T>(new T[width]);
    var saved = new List<(ValueList<T> Slots, int Next, int Count, int End)>();
    int next = 0;
    for (int i = 0; i < samples.Length; ++i)
    {
        live[i] = push(samples[i]);
        edits[next] = samples[i];
        ring = ring.SetItem(next, samples[i]);
        next = (next + 1) % width;
        saved.Add((ring, next, live[i].Count, i + 1));
        if (i % 2 == 0)
            saved.Add((edits.ToValueList(), next, live[i].Count, i + 1));
    }

    // Verify earlier snapshots after replacing every slot in both live rings.
    for (int slot = 0; slot < width; ++slot)
    {
        edits[slot] = samples[0];
        ring = ring.SetItem(slot, samples[0]);
    }

    int continued = 0;
    foreach (var (slots, cursor, count, end) in saved)
    {
        var replay = newStream();
        int first = (cursor + width - count) % width;
        WindowStatistics state = default;
        for (int j = 0; j < count; ++j)
        {
            T sample = slots[(first + j) % width];
            if (!EqualityComparer<T>.Default.Equals(sample, samples[end - count + j]))
                throw new InvalidOperationException($"History changed at {end}");
            state = replay(sample);
        }
        if (state != live[end - 1]) throw new InvalidOperationException($"Replay failed at {end}");
        for (int j = end; j < samples.Length; ++j)
        {
            if (replay(samples[j]) != live[j]) throw new InvalidOperationException($"Resume failed at {j}");
            continued++;
        }
    }
    Console.WriteLine($"{typeof(T).Name} width={width} saved={saved.Count} continued={continued}");
}

#if MISUSE
var counts = new ValueList<int>(new[] { 1 });
var readings = new ValueList<double>(new[] { 0.1 });
counts.SetItem(0, 2);                           // VC002
readings.SetItem(0, 0.2);                       // VC002
new ValueListBuilder<int>(counts).ToValueList(); // VC003
new ValueListBuilder<double>(readings).ToValueList(); // VC003
#endif
