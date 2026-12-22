using BenchmarkDotNet.Attributes;

namespace Immutive.ValueCollections.Benchmarks;

public enum ArrayEqualityPolicy { Default, Modulo17 }
public enum ArrayEqualityInput { Equal, LastDifferent }

/// <summary>Measures the default fast path and an explicit comparer fallback with independent input.</summary>
[MemoryDiagnoser]
public class ArrayEqualityPathBenchmarks
{
    [Params(32, 4096)] public int N { get; set; }
    [ParamsAllValues] public ArrayEqualityPolicy Policy { get; set; }
    [ParamsAllValues] public ArrayEqualityInput Input { get; set; }

    private int[] left = null!;
    private int[] right = null!;
    private IEqualityComparer<int> comparer = null!;
    private ValueArray<int> valueLeft = null!;
    private ValueArray<int> valueRight = null!;

    [GlobalSetup]
    public void Setup()
    {
        comparer = Policy == ArrayEqualityPolicy.Default
            ? EqualityComparer<int>.Default : Modulo17Comparer.Instance;
        left = Enumerable.Range(0, N).ToArray();
        // The custom-comparer inputs differ as integers but are equivalent under
        // the configured policy. A default-comparer fast path would be incorrect.
        int offset = Policy == ArrayEqualityPolicy.Default ? 0 : 17 * 64;
        right = left.Select(value => value + offset).ToArray();
        if (Input == ArrayEqualityInput.LastDifferent) right[N - 1]++;
        valueLeft = new(left, comparer);
        valueRight = new(right, comparer);
    }

    [Benchmark(Baseline = true)]
    public bool BclSpanEquals() => left.AsSpan().SequenceEqual(right.AsSpan(), comparer);

    [Benchmark]
    public bool ValueEquals() => valueLeft.Equals(valueRight);

    private sealed class Modulo17Comparer : IEqualityComparer<int>
    {
        internal static readonly Modulo17Comparer Instance = new();
        public bool Equals(int x, int y) => x % 17 == y % 17;
        public int GetHashCode(int value) => value % 17;
    }
}

internal static class ArrayEqualityPathChecks
{
    internal static void Run()
    {
        foreach (int size in new[] { 32, 4096 })
            foreach (var policy in Enum.GetValues<ArrayEqualityPolicy>())
                foreach (var input in Enum.GetValues<ArrayEqualityInput>())
                {
                    var workload = new ArrayEqualityPathBenchmarks { N = size, Policy = policy, Input = input };
                    workload.Setup();
                    bool expected = input == ArrayEqualityInput.Equal;
                    if (workload.BclSpanEquals() != expected || workload.ValueEquals() != expected)
                        throw new InvalidOperationException($"Array equality workload mismatch: {size}/{policy}/{input}.");
                }
        Console.WriteLine("Array equality path checks passed: 16 cases; independent inputs; default/custom comparer; equal/last-different; N=32,4096.");
    }
}
