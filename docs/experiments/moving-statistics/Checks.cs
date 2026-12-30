using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MathNet.Numerics.Statistics;

public class Program
{
    const double N = double.NaN, P = double.PositiveInfinity, M = double.NegativeInfinity;
    static int failed, passed;

    static void Check(string name, Action test)
    {
        try { test(); passed++; Console.WriteLine($"PASS {name}"); }
        catch (Exception e) { failed++; Console.WriteLine($"FAIL {name} {e.GetType().Name} {e.Message}"); }
    }

    static void Require(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
    }

    static T Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T ex) when (ex.GetType() == typeof(T)) { return ex; }
        throw new Exception($"expected {typeof(T).Name}");
    }

    static long Bits(double x) => BitConverter.DoubleToInt64Bits(x);

    static void Near(double want, double got, string label)
    {
        if (double.IsNaN(want) && double.IsNaN(got)) return;
        if (Bits(want) == Bits(got)) return;
        if (double.IsFinite(want) && double.IsFinite(got) && !(want == 0 && got == 0)
            && Math.Abs(want - got) <= 1e-11 * Math.Max(1, Math.Abs(want))) return;
        throw new Exception($"{label} expected {want:R} got {got:R}");
    }

    static void Observe(MovingStatistics x, int width, long count, double min, double max,
        double mean, double variance, double population)
    {
        Require(x.WindowSize == width, "WindowSize");
        Require(x.Count == count, $"Count expected {count} got {x.Count}");
        Near(min, x.Minimum, "Minimum");
        Near(max, x.Maximum, "Maximum");
        Near(mean, x.Mean, "Mean");
        Near(variance, x.Variance, "Variance");
        Near(population, x.PopulationVariance, "PopulationVariance");
        Near(Math.Sqrt(variance), x.StandardDeviation, "StandardDeviation");
        Near(Math.Sqrt(population), x.PopulationStandardDeviation, "PopulationStandardDeviation");
    }

    // Small finite windows have an independent two-pass reference.
    static void Finite(MovingStatistics x, int width, params double[] history)
    {
        double[] w = history.TakeLast(width).ToArray();
        double mean = w.Average();
        double ss = w.Sum(v => (v - mean) * (v - mean));
        Observe(x, width, w.Length, w.Min(), w.Max(), mean,
            w.Length < 2 ? N : ss / (w.Length - 1), w.Length < 2 ? N : ss / w.Length);
    }

    static void Same(MovingStatistics actual, MovingStatistics control)
    {
        Observe(actual, control.WindowSize, control.Count, control.Minimum, control.Maximum,
            control.Mean, control.Variance, control.PopulationVariance);
#if S3
        Window(actual.CaptureWindow(), control.WindowSize, control.CaptureWindow().ToArray());
#endif
    }

    // Continue far enough to reveal latent errors in eviction, moments and special-value lifetime.
    static void Continue(MovingStatistics actual, MovingStatistics control)
    {
        Same(actual, control);
        foreach (double v in new double[] { 8, 3, 5, 19, 6, -11, 12, 1, 4, 7 })
        {
            actual.Push(v);
            control.Push(v);
            Same(actual, control);
        }
    }

    // A single-use external sequence with independently observable failure points.
    sealed class Feed(params double[] data) : IEnumerable<double>, IEnumerator<double>
    {
        public string Fault { get; init; } = "";
        public Action Inspect { get; init; } = () => { };
        public readonly Exception Error = new InvalidOperationException("feed");
        public int Moves, Disposals;
        int opens;
        void Visit(string point)
        {
            Inspect();
            if (Fault == point) throw Error;
        }
        public IEnumerator<double> GetEnumerator()
        {
            Require(++opens == 1, "second enumeration");
            Visit("open");
            return this;
        }
        public bool MoveNext()
        {
            Moves++;
            Visit("move" + Moves);
            return Moves <= data.Length;
        }
        public double Current
        {
            get { Visit("read" + Moves); return data[Moves - 1]; }
        }
        public void Dispose() { Disposals++; Visit("dispose"); }
        public void Reset() => throw new NotSupportedException();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        object IEnumerator.Current => Current;
    }

    static void Surface()
    {
        var type = typeof(MovingStatistics);
        Require(type.IsPublic && type.IsClass && !type.IsSealed && !type.IsAbstract, "class");
        foreach (string name in new[] { "WindowSize", "Count", "Minimum", "Maximum", "Mean",
            "Variance", "PopulationVariance", "StandardDeviation", "PopulationStandardDeviation" })
        {
            var p = type.GetProperty(name)!;
            var expected = name == "Count" ? typeof(long) : name == "WindowSize" ? typeof(int) : typeof(double);
            Require(p.PropertyType == expected && p.GetMethod is { IsPublic: true, IsStatic: false }
                && p.SetMethod?.IsPublic != true, name);
        }
        Require(type.GetMethod("Push", new[] { typeof(double) })!.ReturnType == typeof(void), "Push");
        Require(type.GetMethod("PushRange", new[] { typeof(IEnumerable<double>) })!.ReturnType == typeof(void), "PushRange");
        var x = new MovingStatistics(windowSize: 2, values: new double[] { 2 });
        x.Push(value: 4);
        x.PushRange(values: Array.Empty<double>());
        Finite(x, 2, 2, 4);
    }

    static void Baseline()
    {
        Check("S0.surface", Surface);
        Check("S0.empty", () => Observe(new MovingStatistics(3), 3, 0, N, N, N, N, N));
        Check("S0.exceptions", () =>
        {
            foreach (int size in new[] { 0, -5 })
            {
                Require(Throws<ArgumentException>(() => new MovingStatistics(size)).ParamName == "windowSize", "width");
                Require(Throws<ArgumentException>(() => new MovingStatistics(size, null!)).ParamName == "windowSize", "precedence");
            }
            Throws<NullReferenceException>(() => new MovingStatistics(2, null!));
            var x = new MovingStatistics(2, new double[] { 4 });
            Throws<NullReferenceException>(() => x.PushRange(null!));
            Finite(x, 2, 4);
        });
        foreach (int width in new[] { 1, 2, 4, 8 })
            Check($"S0.roll.{width}", () =>
            {
                var x = new MovingStatistics(width);
                var history = new List<double>();
                for (int i = 0; i < 57; i++)
                {
                    double v = (i * i + 5 * i + 3) % 31 - 8;
                    history.Add(v);
                    x.Push(v);
                    Finite(x, width, history.ToArray());
                }
            });
        Check("S0.zero", () =>
        {
            var x = new MovingStatistics(2, new[] { -0d, 0d });
            Observe(x, 2, 2, -0d, -0d, 0, 0, 0);
            x.Push(0);
            Observe(x, 2, 2, 0, 0, 0, 0, 0);
        });
        Check("S0.enumeration", () =>
        {
            var feed = new Feed(11, -2, 4);
            var x = new MovingStatistics(3, feed);
            Require(feed.Moves == 4 && feed.Disposals == 1, "ctor traversal");
            var broken = new Feed(7, 9, 6) { Fault = "read3" };
            var error = Throws<InvalidOperationException>(() => x.PushRange(broken));
            Require(ReferenceEquals(error, broken.Error) && broken.Disposals == 1, "propagation");
            Finite(x, 3, 4, 7, 9);
            x.Push(12);
            Finite(x, 3, 7, 9, 12);
        });
        Check("S0.integration", () =>
        {
            double[] means = new[] { 7d, N, 11, 7, 3, 5 }.MovingAverage(3).ToArray();
            double[] expected = { 7, N, N, N, 7, 5 };
            Require(means.Length == expected.Length, "output length");
            for (int i = 0; i < means.Length; ++i) Near(expected[i], means[i], "mean " + i);
        });

        // These are observations of 84e9432, not mathematical reference values.
        Check("S0.legacy.infinity", () =>
        {
            var x = new MovingStatistics(3);
            x.Push(M);
            Observe(x, 3, 1, M, M, M, N, N);
            x.Push(P);
            Observe(x, 3, 2, M, P, N, N, N);
            x.PushRange(new double[] { 5, 7 });
            Observe(x, 3, 4, 5, P, P, P, P);
            x.Push(9);
            Observe(x, 3, 5, 5, 9, 7, 4, 8d / 3);
        });
        Check("S0.legacy.extremum", () =>
        {
            var x = new MovingStatistics(3, new[] { 1d, 2, P, 3, 4 });
            Observe(x, 3, 5, 1, P, P, P, P);
        });
        Check("S0.legacy.nan", () =>
        {
            var x = new MovingStatistics(3, new[] { 1d, 2, N, 1, 2 });
            Observe(x, 3, 5, N, N, N, N, N);
            x.Push(3);
            Observe(x, 3, 6, 1, 3, 2, 1.25, 2.5 / 3);
        });
        Check("S0.legacy.cursor", () =>
        {
            var x = new MovingStatistics(3, new[] { 0d, 1, 2, 3, N, 10, 20, 30, 40 });
            Observe(x, 3, 7, 10, 40, 80d / 3, 703d / 3, 1406d / 9);
        });
    }

#if S1
    static readonly double[] Seed = { 4, -2, 3, 11, 5, P, N, 7 };
    static void Atomic()
    {
        Check("S1.null", () =>
        {
            var x = new MovingStatistics(4, Seed);
            Require(Throws<ArgumentNullException>(() => x.TryPushFiniteRange(values: null!)).ParamName == "values", "null");
            Continue(x, new MovingStatistics(4, Seed));
        });
        foreach (var batch in new[] { Array.Empty<double>(), new double[] { -0d, 12, 3, -4, 7, 11, 8 } })
            Check($"S1.commit.{batch.Length}", () =>
            {
                var x = new MovingStatistics(4, Seed);
                var control = new MovingStatistics(4, Seed);
                var feed = new Feed(batch) { Inspect = () => Same(x, control) };
                Require(x.TryPushFiniteRange(feed), "rejected finite input");
                Require(feed.Moves == batch.Length + 1 && feed.Disposals == 1, "traversal");
                foreach (double value in batch) control.Push(value);
                Continue(x, control);
            });
        foreach (double bad in new[] { P, M, N })
            Check($"S1.reject.{bad}", () =>
            {
                var x = new MovingStatistics(4, Seed);
                var control = new MovingStatistics(4, Seed);
                var feed = new Feed(3, 1, 8, 11, 14, bad, 23) { Fault = "move7", Inspect = () => Same(x, control) };
                Require(!x.TryPushFiniteRange(feed), "accepted nonfinite");
                Require(feed.Moves == 6 && feed.Disposals == 1, "early termination");
                Continue(x, control);
            });
        foreach (string fault in new[] { "open", "move3", "read3", "dispose", "dispose-reject" })
            Check($"S1.exception.{fault}", () =>
            {
                var x = new MovingStatistics(3, new double[] { 2, 4, 7, 11 });
                var control = new MovingStatistics(3, new double[] { 2, 4, 7, 11 });
                bool reject = fault == "dispose-reject";
                var feed = new Feed(5, 8, reject ? M : 13)
                    { Fault = reject ? "dispose" : fault, Inspect = () => Same(x, control) };
                var thrown = Throws<InvalidOperationException>(() => x.TryPushFiniteRange(feed));
                Require(ReferenceEquals(thrown, feed.Error), "exception identity");
                Require(feed.Disposals == (fault == "open" ? 0 : 1), "disposal count");
                Continue(x, control);
            });
    }
#endif

#if S2
    static void Branches()
    {
        foreach (var source in new[] { Array.Empty<double>(), new double[] { 2, 4, -1, 3, 8 }, Seed })
            Check($"S2.fork.{source.Length}", () =>
            {
                var x = new MovingStatistics(4, source);
                var control = new MovingStatistics(4, source);
                MovingStatistics first = x.Fork();
                MovingStatistics second = first.Fork();
                Require(!ReferenceEquals(x, first) && !ReferenceEquals(first, second) && !ReferenceEquals(x, second), "identity");
                Same(first, control);
                Same(second, control);
                x.PushRange(new double[] { 100, 300, -12, 44, 11 });
                Continue(first, control);
                Require(!second.TryPushFiniteRange(new[] { 8d, M }), "rejection");
                Require(second.TryPushFiniteRange(new double[] { -11, 8 }), "commit");
                Continue(second, new MovingStatistics(4, source.Concat(new double[] { -11, 8 })));
                Continue(x, new MovingStatistics(4, source.Concat(new double[] { 100, 300, -12, 44, 11 })));
            });
    }
#endif

#if S3
    static void Window(WindowSnapshot snapshot, int width, params double[] history)
    {
        IReadOnlyList<double> view = snapshot;
        double[] expected = history.TakeLast(width).ToArray();
        Require(snapshot.WindowSize == width && snapshot.Count == expected.Length && view.Count == expected.Length, "shape");
        var bits = expected.Select(Bits).ToArray();
        Require(view.Select(Bits).SequenceEqual(bits), "generic order/bits");
        Require(((IEnumerable)view).Cast<object>().Select(v => Bits((double)v)).SequenceEqual(bits), "non-generic order/bits");
        for (int i = 0; i < bits.Length; ++i)
            Require(Bits(snapshot[i]) == bits[i] && Bits(view[i]) == bits[i], "index " + i);
        Throws<ArgumentOutOfRangeException>(() => { _ = snapshot[-1]; });
        Throws<ArgumentOutOfRangeException>(() => { _ = view[expected.Length]; });
    }

    static void Snapshots()
    {
        var nan1 = BitConverter.Int64BitsToDouble(0x7ff8000000000023L);
        var nan2 = BitConverter.Int64BitsToDouble(0x7ff8000000000052L);
        Check("S3.surface", () =>
        {
            var t = typeof(WindowSnapshot);
            Require(t.IsClass && t.IsSealed && t.IsPublic && t.Namespace == typeof(MovingStatistics).Namespace, "type");
            Require(t.GetProperty("WindowSize")!.PropertyType == typeof(int)
                && t.GetProperty("WindowSize")!.SetMethod?.IsPublic != true, "WindowSize");
            Window(new MovingStatistics(2).CaptureWindow(), 2);
        });
        foreach (int width in new[] { 1, 3, 6 })
            Check($"S3.order.{width}", () =>
            {
                var history = new List<double>();
                var x = new MovingStatistics(width);
                var saved = new List<WindowSnapshot>();
                foreach (double d in new[] { -0d, P, nan1, M, 3, 2, nan2, 0, -0d, -1, 7, 91 })
                {
                    x.Push(d);
                    history.Add(d);
                    saved.Add(x.CaptureWindow());
                    Window(saved[^1], width, history.ToArray());
                }
                for (int i = 0; i < saved.Count; i++) Window(saved[i], width, history.Take(i + 1).ToArray());
            });
        Check("S3.equality", () =>
        {
            var x = new MovingStatistics(3, new[] { P, 2, 3, nan1, -0d, 7 });
            var a = x.CaptureWindow();
            var b = new MovingStatistics(3, new[] { nan2, 0d, 7 }).CaptureWindow();
            IEquatable<WindowSnapshot> key = a;
            var map = new Dictionary<WindowSnapshot, int> { [a] = 41 };
            x.PushRange(new double[] { 20, -3, -1, 5 });
            Window(a, 3, nan1, -0d, 7);
            Require(key.Equals(b) && b.Equals(a) && a.Equals((object)b) && b.Equals((object)a), "equal");
            Require(!key.Equals(null) && !a.Equals((object)7), "unrelated");
            Require(a.GetHashCode() == b.GetHashCode() && map[b] == 41, "hash");
            foreach (var other in new[] {
                new MovingStatistics(4, new[] { nan1, -0d, 7 }),
                new MovingStatistics(3, new[] { 7, -0d, nan1 }),
                new MovingStatistics(3, new[] { nan1, -0d, 8 }),
                new MovingStatistics(3, new[] { nan1, -0d }) })
            {
                var c = other.CaptureWindow();
                Require(!key.Equals(c) && !a.Equals((object)c) && !map.ContainsKey(c), "different");
            }
        });
        Check("S3.branch-and-failure", () =>
        {
            var x = new MovingStatistics(4, Seed);
            var frozen = x.CaptureWindow();
            var fork = x.Fork();
            Window(fork.CaptureWindow(), 4, Seed);
            Require(!fork.TryPushFiniteRange(new[] { 12d, -0d, nan2 }), "reject");
            Window(fork.CaptureWindow(), 4, Seed);
            Require(fork.TryPushFiniteRange(new double[] { -0d, 5 }), "commit");
            Window(fork.CaptureWindow(), 4, N, 7, -0d, 5);
            Window(x.CaptureWindow(), 4, Seed);
            var feed = new Feed(nan1, M, 73) { Fault = "move3" };
            Throws<InvalidOperationException>(() => x.PushRange(feed));
            Window(x.CaptureWindow(), 4, N, 7, nan1, M);
            Window(fork.CaptureWindow(), 4, N, 7, -0d, 5);
            Window(frozen, 4, Seed);
        });
    }
#endif

    public static int Main()
    {
        Baseline();
#if S1
        Atomic();
#endif
#if S2
        Branches();
#endif
#if S3
        Snapshots();
#endif
        Console.WriteLine($"TOTAL {passed + failed} PASS {passed} FAIL {failed}");
        return failed == 0 ? 0 : 1;
    }
}
