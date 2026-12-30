using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using Immutive.ValueCollections;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string arm = args[0], round = args[1];
bool manual = arm == "manual";
StartupHook.Initialize();

foreach (int size in new[] { 128, 4096 })
{
    var values = Enumerable.Range(0, size).ToArray();
    var native = values.ToImmutableSortedSet();
    var product = new ValueSortedSet<int>(values);
    var copy = new ValueSortedSet<int>(values.Reverse());
    var nativeCopy = values.Reverse().ToImmutableSortedSet();
    int calls = 262144 / size;
    void Measure(string operation, int n, Func<bool> check)
    {
        for (int i = 0; i < Math.Min(n, 256); i++)
            if (!check()) throw new Exception(operation);
        GC.Collect();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < n; i++)
            if (!check()) throw new Exception(operation);
        long ticks = Stopwatch.GetTimestamp() - start;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Console.WriteLine($"{arm},{round},{size}-{operation},{n},{ticks * 1e9 / Stopwatch.Frequency / n:F3},{(double)bytes / n:F2},,");
    }
    void Check(string operation, IEnumerable<int> input, bool expected, int n)
    {
        if (new HashSet<int>(values).SetEquals(input) != expected) throw new Exception("fixture");
        if (manual) Measure(operation, n, () => SameSet(native, input) == expected);
        else Measure(operation, n, () => product.SetEquals(input) == expected);
    }

    Check("ordered", values, true, calls);
    Check("stream", values.Where(_ => true), true, calls);
    if (manual) Measure("snapshot", calls, () => SameSet(native, nativeCopy));
    else Measure("snapshot", calls, () => product.SetEquals(copy));
    Check("first", values.Prepend(-1).Take(size).ToArray(), false, calls);
    Check("last", values.SkipLast(1).Append(size).ToArray(), false, calls);
    Check("duplicate", values.Append(0).ToArray(), true, calls);
    Check("missing-member", values.SkipLast(1).Append(0).ToArray(), false, calls);
    Check("reverse", values.Reverse().ToArray(), true, calls);
    Check("collection", values.ToList(), true, calls);
    Check("repeat", Enumerable.Repeat(0, size * 8).ToArray(), false, calls / 4);
    if (manual)
    {
        Measure("add-remove", 8192, () => native.Add(size).Remove(size).Count == size);
        Measure("remove-absent", 16384, () => ReferenceEquals(native, native.Remove(-1)));
        Keep(native, (x, i) => x.Remove(i - 1).Add(i), x => x.Contains(size + 2047));
    }
    else
    {
        Measure("add-remove", 8192, () => product.Add(size).Remove(size).Count == size);
        Measure("remove-absent", 16384, () => ReferenceEquals(product, product.Remove(-1)));
        Keep(product, (x, i) => x.Remove(i - 1).Add(i), x => x.Contains(size + 2047));
    }

    void Keep<T>(T current, Func<T, int, T> edit, Func<T, bool> valid)
    {
        var history = new T[2048];
        long before = GC.GetTotalMemory(true);
        for (int i = 0; i < history.Length; i++)
            history[i] = current = edit(current, size + i);
        long retained = GC.GetTotalMemory(true) - before;
        if (valid(history[0]) || !valid(history[^1])) throw new Exception("history");
        Console.WriteLine($"{arm},{round},{size}-keep,{history.Length},,,{retained},");
        GC.KeepAlive(history);
    }
}

// Default int equality only. Count each distinct rank once after the first mismatch.
static bool SameSet(ImmutableSortedSet<int> set, IEnumerable<int> other)
{
    ArgumentNullException.ThrowIfNull(other);
    using var input = other.GetEnumerator();
    using var sorted = set.GetEnumerator();
    int matched = 0;
    while (input.MoveNext())
    {
        int value = input.Current;
        if (sorted.MoveNext() && sorted.Current == value)
        {
            matched++;
            continue;
        }
        int index = set.IndexOf(value);
        if (index < 0) return false;
        int words = (set.Count - matched + 63) / 64;
        Span<ulong> seen = words <= 64 ? stackalloc ulong[words] : new ulong[words];
        seen.Clear();
        int total = matched;
        while (true)
        {
            if (index >= matched)
            {
                int offset = index - matched;
                ref ulong word = ref seen[offset >> 6];
                ulong bit = 1UL << (offset & 63);
                if ((word & bit) == 0) { word |= bit; total++; }
            }
            if (!input.MoveNext()) return total == set.Count;
            index = set.IndexOf(input.Current);
            if (index < 0) return false;
        }
    }
    return matched == set.Count;
}

// For the existing calendar binaries record the actual loaded files, after measurement.
public static class StartupHook
{
    public static void Initialize()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var name = assembly.GetName();
                if (name.Name is "Quartz" or "Immutive.ValueCollections" or "Bench" or "Run" or "Probe")
                {
                    byte[] data = File.ReadAllBytes(assembly.Location);
                    Console.Error.WriteLine($"{name.Name},{name.Version},{data.Length},{Convert.ToHexStringLower(SHA256.HashData(data))}");
                }
            }
        };
    }
}
