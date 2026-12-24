using System.Collections.Immutable;
using Immutive.ValueCollections;
using MathNet.Numerics.Interpolation;
using C5Array = C5.SortedArray<double>;

// All benchmark adapters operate on *strictly increasing* finite knots. Never sort or
// deduplicate an invalid input to make it fit a competitor's API. Mutable storage stays private.
internal static class Workload
{
    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Different output or invalid reference");
    }

    private static void Finite(double q)
    {
        if (!double.IsFinite(q)) throw new ArgumentOutOfRangeException(nameof(q));
    }

    private static double[] Checked(double[] source)
    {
        double[] x = source.AsSpan().ToArray();
        Validate(x);
        return x;
    }

    private static void Validate(double[] x)
    {
        double previous = double.NegativeInfinity;
        foreach (double v in x)
        {
            if (!(v > previous && double.IsFinite(v))) throw new ArgumentException("Not increasing");
            previous = v;
        }
    }

    private static double[] Update(double[] x, int i, double v)
    {
        var next = x.AsSpan().ToArray();
        next[i] = v;
        return next;
    }

    private static C5Array C5Copy(IEnumerable<double> source)
    {
        var result = new C5Array();
        result.AddSorted(source);
        return result;
    }

    private static int Binary(double[] x, double q)
    {
        int lo = 0, hi = x.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (x[mid] < q) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static int Rank(int index) => index < 0 ? ~index : index;

    private static double Sum(double[] x)
    {
        double sum = 0;
        foreach (double v in x) sum += v;
        return sum;
    }

    internal static void Run(int n, bool grid, int rounds, TextWriter csv)
    {
        string source = grid ? "recipe" : "observed";
        var measure = new Measure(csv, n, source, rounds);
        var rng = new Random(123);
        // Recipe = (0, 1/8, n). Observations vary in spacing. All knots and test
        // interpolants are dyadic, so we can demand exact agreement even from a spline.
        double[] Generate()
        {
            var r = new double[n];
            for (int i = 0; i < r.Length; i++) r[i] = i * 0.125;
            return r;
        }
        double[] x = Generate();
        if (!grid)
            for (int i = 0; i < n; i++) x[i] += (i / 7) * 0.125;
        double[] y = Enumerable.Range(0, n).Select(i => (double)(i % 31)).ToArray();
        double[] Materialize() => grid ? Generate() : Checked(x);
        const int size = 1024, mask = size - 1;
        var query = new double[size];
        var expected = new double[size];
        var ranks = new int[size];
        var windows = new (int, int)[size];
        for (int j = 0; j < size; j++)
        {
            int k = rng.Next(n - 1);
            query[j] = j % 2 == 0 ? x[k] : (x[k] + x[k + 1]) / 2;
            expected[j] = j % 2 == 0 ? y[k] : (y[k] + y[k + 1]) / 2;
            // Linear reference, independent of all bisections and inverse formulas.
            int i = 0;
            while (i < n && x[i] < query[j]) i++;
            ranks[j] = i;
            while (i < n && x[i] <= query[j] + 1) i++;
            windows[j] = (ranks[j], i - ranks[j]);
        }

        double[] ordered = query.Order().ToArray();
        // Cheap and expensive implementations see the same four cases per round.
        int Sample(int i) => i * 193 & mask;
        int WriteIndex(int seed) => (seed * 7919) & (n - 1);
        // Precompute one independent linear reference for every timed pipeline seed.
        var seeds = Enumerable.Range(0, Math.Clamp(rounds, 12, size / 4) * 4).Select(Sample).ToArray();
        var pipelines = new Dictionary<int, Dictionary<int, long>>();
        foreach (int writes in new[] { 0, 1, 16 })
        {
            pipelines[writes] = [];
            foreach (int seed in seeds)
            {
                double[] reference = (double[])x.Clone();
                long total = 0;
                for (int j = 0; j < 64; j++)
                {
                    if (writes > 0 && j % (64 / writes) == 0) reference[WriteIndex(seed + j)] += 0.03125;
                    int i = 0;
                    while (i < n && reference[i] < query[(seed + j) & mask]) i++;
                    total += i;
                }
                pipelines[writes].Add(seed, total);
            }
        }

        void Register<T>(string name, Func<T> build, Func<T, int, double> get,
            Func<T, double, int> rank, Func<T, double> sum, Func<T, int, double, T> replace,
            int estimate, bool semantic = false) where T : class
        {
            T old = build();
            int Lower(T a, double q)
            {
                if (!semantic) Finite(q);
                return rank(a, q);
            }
            (int, int) Window(T a, double lo, double hi)
            {
                if (semantic) return ((Axis)(object)a).Range(lo, hi);
                Finite(lo);
                Finite(hi);
                if (lo > hi) throw new ArgumentOutOfRangeException(nameof(hi));
                int first = rank(a, lo);
                int end = hi == double.MaxValue ? n : rank(a, Math.BitIncrement(hi));
                return (first, end - first);
            }
            T Edit(T a, int i, double v)
            {
                if (!semantic)
                {
                    Finite(v);
                    if ((uint)i >= (uint)n || (i > 0 && get(a, i - 1) >= v) || (i + 1 < n && v >= get(a, i + 1)))
                        throw new ArgumentException("Order violation");
                }
                return replace(a, i, v);
            }
            double[] Extract(T a, double q)
            {
                var (start, count) = Window(a, q, q + 1);
                var result = new double[count];
                for (int i = 0; i < count; i++) result[i] = get(a, start + i);
                return result;
            }
            // Charge complete snapshot creation, then 64 queries with independent point edits.
            double Pipeline(int writes, int seed)
            {
                T current = build();
                double total = 0;
                for (int j = 0; j < 64; j++)
                {
                    if (writes > 0 && j % (64 / writes) == 0)
                    {
                        int k = WriteIndex(seed + j);
                        current = Edit(current, k, get(current, k) + 0.03125);
                    }
                    total += Lower(current, query[(seed + j) & mask]);
                }
                return total;
            }

            Require(sum(old) == Sum(x));
            for (int i = 0; i < n; i++) Require(get(old, i) == x[i]);
            for (int j = 0; j < size; j++)
            {
                Require(Lower(old, query[j]) == ranks[j]);
                Require(Window(old, query[j], query[j] + 1) == windows[j]);
                var (start, count) = windows[j];
                Require(x.AsSpan(start, count).SequenceEqual(Extract(old, query[j])));
            }
            T changed = Edit(old, n / 2, x[n / 2] + 0.03125);
            for (int i = 0; i < n; i++)
                Require(get(old, i) == x[i] && get(changed, i) == x[i] + (i == n / 2 ? 0.03125 : 0));
            try { Edit(old, 0, x[1]); throw new InvalidOperationException(name); }
            catch (ArgumentException) { }
            foreach (int writes in new[] { 0, 1, 16 })
            {
                foreach (var (seed, total) in pipelines[writes])
                    Require(Pipeline(writes, seed) == total);
                if (rounds > 0) measure.Add($"total64w{writes}", name, i => Pipeline(writes, Sample(i)));
            }
            if (rounds == 0) return;
            measure.Live("live", name, () => build(), estimate);
            measure.Add("build", name, _ => { GC.KeepAlive(build()); return 1; });
            measure.Add("total1", name, i => Lower(build(), query[Sample(i)]));
            measure.Add("lookup", name, i => Lower(old, query[i & mask]));
            measure.Add("sequential", name, i => Lower(old, ordered[i & mask]));
            measure.Add("range", name, i =>
            {
                double q = query[i & mask];
                var (start, count) = Window(old, q, q + 1);
                return start + count * (n + 1d);
            });
            measure.Add("extract", name, i => Sum(Extract(old, query[i & mask])));
            measure.Add("scan", name, _ => sum(old));
            measure.Add("edit", name, i =>
            {
                int k = WriteIndex(Sample(i));
                return get(Edit(old, k, x[k] + 0.03125), k);
            });
        }

        Register("Array", Materialize, (a, i) => a[i], (a, q) => Rank(Array.BinarySearch(a, q)), Sum, Update, 8*n);
        Register("Hand", Materialize, (a, i) => a[i], Binary, Sum, Update, 8*n);
        Register("Tree", () => ImmutableSortedSet.CreateRange(Materialize()), (a, i) => a[i],
            (a, q) => Rank(a.IndexOf(q)), a =>
            {
                double result = 0;
                foreach (double v in a) result += v;
                return result;
            }, (a, i, v) => a.Remove(a[i]).Add(v), 48*n);
        Register("C5", () => C5Copy(Materialize()), (a, i) => a[i], (a, q) => a.CountTo(q),
            a =>
            {
                double result = 0;
                for (int i = 0; i < a.Count; i++) result += a[i];
                return result;
            }, (a, i, v) =>
            {
                var copy = C5Copy(a);
                copy.Remove(a[i]);
                copy.Add(v);
                return copy;
            }, 12*n);
        // Only the new local buffer is transferred. No reference to it escapes.
        ValueArray<double> Values()
        {
            double[] owned = Materialize();
            return ValueArray<double>.UnsafeMoveFrom(ref owned);
        }
        int ValueRank(ValueArray<double> a, double q)
        {
            int lo = 0, hi = a.Count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (a[mid] < q) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
        Register("ValueArray", Values, (a, i) => a[i], ValueRank, a =>
        {
            double result = 0;
            for (int i = 0; i < a.Count; i++) result += a[i];
            return result;
        }, (a, i, v) => a.SetItem(i, v), 8*n);

        void Typed(string name, Func<Axis> build, int bytes)
        {
            Axis axis = build();
            double Indexed()
            {
                double result = 0;
                for (int i = 0; i < axis.Count; i++) result += axis[i];
                return result;
            }
            Require(Indexed() == Sum(x));
            if (rounds > 0) measure.Add("scan", "Indexed" + name, _ => Indexed());
            Register(name, build, (a, i) => a[i], (a, q) => a.LowerBound(q), a => a.Sum(), (a, i, v) => a switch
            {
                UniformAxis u => u.With(i, v),
                StrictAxis s => s.With(i, v),
                _ => throw new InvalidOperationException()
            }, bytes, true);
        }
        Typed("Strict", () => StrictAxis.Copy(grid ? Generate() : x), 8*n);
        if (grid) Typed("Uniform", () => UniformAxis.Create(0, 0.125, n), 48);

        var uniform = UniformAxis.Create(0, 0.125, n);
        int Bisect(double q)
        {
            int lo = 0, hi = uniform.Count;
            while (lo < hi)
            {
                int mid = lo + ((hi - lo) >> 1);
                if (uniform[mid] < q) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }
        if (grid)
            for (int i = 0; i < size; i++) Require(Bisect(query[i]) == ranks[i] && Math.Ceiling(query[i] * 8) == ranks[i]);
        if (rounds > 0)
        {
            measure.Add("lookup", "Unchecked", i => Binary(x, query[i & mask]));
            measure.Add("lookup", "Recheck", i =>
            {
                double q = query[i & mask];
                Validate(x);
                Finite(q);
                return Binary(x, q);
            });
            if (grid)
            {
                // A deliberately different input, where the sufficient O(1) certificate fails.
                measure.Add("tightBuild", "Uniform", _ =>
                {
                    GC.KeepAlive(UniformAxis.Create(9007199254740992d, 2, n));
                    return 1;
                });
                measure.Add("lookup", "GridBinary", i =>
                {
                    double q = query[i & mask];
                    Finite(q);
                    return Bisect(q);
                });
                measure.Add("lookup", "FixedStep", i =>
                {
                    double q = query[i & mask];
                    Finite(q);
                    return Math.Clamp(Math.Ceiling(q * 8), 0, n);
                });
            }
            else
            {
                measure.Live("slice8", "Strict", () => StrictAxis.Copy(x).Slice(n / 2, 8), 8*n);
                measure.Live("slice8", "Copy8", () => StrictAxis.Copy(x.AsSpan(n / 2, 8)), 128);
            }
        }

        void Series<T>(string name, Func<T> build, Func<T, double, double> at, int estimate) where T : class
        {
            T model = build();
            for (int j = 0; j < size; j++) Require(at(model, query[j]) == expected[j]);
            Require(at(model, x[^1]) == y[^1]);
            foreach (double q in new[] { double.NaN, -1, x[^1] + 1 })
            {
                try { at(model, q); throw new InvalidOperationException(name); }
                catch (ArgumentException) { }
            }
            if (rounds == 0) return;
            measure.Live("seriesLive", name, () => build(), estimate);
            measure.Add("seriesBuild", name, _ => { GC.KeepAlive(build()); return 1; });
            measure.Add("interpolate", name, i => at(model, query[i & mask]));
        }
        double[] Ordinates()
        {
            double[] samples = (double[])y.Clone();
            foreach (double v in samples) Finite(v);
            return samples;
        }
        // Competitors share the finite, dyadic workload only. No extreme-value equivalence assumed.
        double Interpolate(Pair p, double q, int i)
        {
            Finite(q);
            if (i < n && q == p.X[i]) return p.Y[i];
            if (i == 0 || i == n) throw new ArgumentOutOfRangeException(nameof(q));
            return p.Y[i - 1] + (p.Y[i] - p.Y[i - 1]) * ((q - p.X[i - 1]) / (p.X[i] - p.X[i - 1]));
        }
        Pair Samples() => new(Materialize(), Ordinates());
        Series("Hand", Samples, (p, q) => Interpolate(p, q, Binary(p.X, q)), 16*n);
        Series("Array", Samples, (p, q) => Interpolate(p, q, Rank(Array.BinarySearch(p.X, q))), 16*n);
        Series("ValueArray", () => new ValuePair(Values(), Ordinates()), (p, q) =>
        {
            Finite(q);
            int i = ValueRank(p.X, q);
            if (i < n && q == p.X[i]) return p.Y[i];
            if (i == 0 || i == n) throw new ArgumentOutOfRangeException(nameof(q));
            return p.Y[i - 1] + (p.Y[i] - p.Y[i - 1]) * ((q - p.X[i - 1]) / (p.X[i] - p.X[i - 1]));
        }, 16*n);
        Series("MathNet", () =>
        {
            var a = Materialize();
            return new Spline(a[^1], LinearSpline.InterpolateSorted(a, Ordinates()));
        }, (p, q) =>
        {
            Finite(q);
            if (q < 0 || q > p.End) throw new ArgumentOutOfRangeException(nameof(q));
            return p.Model.Interpolate(q);
        }, 24*n);
        Series("Strict", () => LinearSeries.Create(StrictAxis.Copy(grid ? Generate() : x), y), (p, q) => p.At(q), 16*n);
        if (grid) Series("Uniform", () => LinearSeries.Create(UniformAxis.Create(0, 0.125, n), y), (p, q) => p.At(q), 8*n);

        Console.WriteLine($"Verified {source} n={n}, {size} probes per implementation");
        measure.Run();
    }

    private sealed record Pair(double[] X, double[] Y);
    private sealed record ValuePair(ValueArray<double> X, double[] Y);
    private sealed record Spline(double End, LinearSpline Model);
}
