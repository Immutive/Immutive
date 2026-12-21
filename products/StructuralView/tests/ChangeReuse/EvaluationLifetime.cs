using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Immutive.StructuralView;

namespace LifetimeTests;

[GenerateStructureSchema("stock")]
internal sealed record Stock(IReadOnlyCollection<int>? Quantities);

[GenerateStructureSchema("orders")]
internal sealed record Order(Line[] Lines);
internal sealed class Line(int index)
{
    internal int Reads;
    internal static bool Fails(int i) => i is 1 or 63 or 64 or 128 or 16384 or 262144;
    public int? Price
    {
        get
        {
            Interlocked.Increment(ref Reads);
            if (Fails(index)) throw new FormatException();
            return index % 2 == 0 ? null : index;
        }
    }
}

internal static class EvaluationLifetime
{
    internal static void Check()
    {
        Enumeration();
        SparseReads();
        UnloadModels();
    }

    private static void Enumeration()
    {
        var manual = StructureSchema.Define<Stock>("stock", b =>
            b.RepeatValues<IReadOnlyCollection<int>?, int>("Quantities", x => x.Quantities));
        foreach (var full in new[] { Stock.StructureSchema, manual, StructureSchema.From<Stock>("stock") })
        {
            var probe = new Quantities(0, false);
            var empty = new Stock(Quantities: null);
            var populated = new Stock(probe);
            var forward = full.Compare(empty, populated);
            Require(probe.Opens == 0 && forward.Changes.Single() is { Kind: StructureChangeKind.Modified,
                Before.Kind: StructureNodeKind.Scalar, Before.Value: null, After.Kind: StructureNodeKind.Group });
            var reverse = full.Compare(populated, empty);
            Require(probe is { Opens: 1, Disposals: 1 } && reverse.Changes.Single() is { Kind: StructureChangeKind.Modified,
                After.Kind: StructureNodeKind.Scalar, After.Value: null, Before.Kind: StructureNodeKind.Group });
            Require(probe is { Opens: 2, Disposals: 2 });

            var items = full.GetRepeat<int>("Quantities");
            var value = items.Element.GetField<int>();
            var all = full.Select(items.All().Get(value));
            var one = full.Select(items.ByIndex(0).Get(value));
            foreach (var schema in new[] { full, all, one })
            {
                // 条件を特定していても、入力の要素を確定する列挙が途中で失敗し得る。
                // Even a targeted selection can fail partway through enumerating the input.
                foreach (bool failLeft in new[] { false, true })
                {
                    var left = new Quantities(0, failLeft);
                    var right = new Quantities(10, !failLeft);
                    var result = schema.Compare(new(left), new(right));
                    Require(left.Opens + right.Opens == 0);
                    var error = Failure(() => result.Changes.ToArray());
                    Require(ReferenceEquals(error, Failure(() => result.Changes.ToArray())));
                    var failed = failLeft ? result.Before : result.After;
                    Require(ReferenceEquals(error, Failure(() => failed.Values.ToArray())));
                    Require(left.Opens == 1 && right.Opens == (failLeft ? 0 : 1));
                    Require(left.Disposals == left.Opens && right.Disposals == right.Opens);
                }
                var first = new Quantities(0, false);
                var second = new Quantities(10, false);
                var comparison = schema.Compare(new(first), new(second));
                using var continued = comparison.Changes.GetEnumerator();
                using (var stopped = comparison.Changes.GetEnumerator())
                    Require(stopped.MoveNext() && continued.MoveNext() && ReferenceEquals(stopped.Current, continued.Current));
                Require(continued.MoveNext() == (schema != one));
                Require(comparison.Changes.Count() == (schema == one ? 1 : 3));
                Require(first is { Opens: 1, Disposals: 1 } && second is { Opens: 1, Disposals: 1 });
            }
        }

        var comparer = EqualityComparer<int>.Create((x, y) => throw new FormatException(), x => x);
        var configured = StructureSchema.From<Stock>("stock", rules => rules.For<int>().Equality(comparer));
        var source = new Quantities(0, false);
        var target = new Quantities(5, false);
        var changes = configured.Compare(new(source), new(target)).Changes;
        Require(source.Opens + target.Opens == 0);
        var failedComparison = Failure(() => changes.Any());
        Require(ReferenceEquals(failedComparison, Failure(() => changes.Any())));
        Require(source is { Opens: 1, Disposals: 1 } && target is { Opens: 1, Disposals: 1 });

        static FormatException Failure(Action read)
        {
            try { read(); }
            catch (FormatException error) { return error; }
            throw new InvalidOperationException("列挙中の例外を確認できません。");
        }
    }

    private sealed class Quantities(int offset, bool fail) : IReadOnlyCollection<int>
    {
        public int Count => 3;
        internal int Opens, Disposals;
        public IEnumerator<int> GetEnumerator()
        {
            Opens++;
            return new Reader(this, offset, fail);
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private sealed class Reader(Quantities owner, int offset, bool fail) : IEnumerator<int>
        {
            private int position;
            public int Current => position + offset;
            object IEnumerator.Current => Current;
            public bool MoveNext()
            {
                if (++position == 2 && fail) throw new FormatException();
                return position <= owner.Count;
            }
            public void Reset() => throw new NotSupportedException();
            public void Dispose() => owner.Disposals++;
        }
    }

    private static void SparseReads()
    {
        var line = StructureSchema.Define<Line>("line", b => b.Scalar("Price", l => l.Price));
        var manual = StructureSchema.Define<Order>("orders", b => b.Repeat("Lines", x => x.Lines, line));
        int[] sizes = [1, 63, 64, 65, 129, 16383, 16384, 16385, 262143, 262144, 262145, 278593];
        foreach (var schema in new[] { Order.StructureSchema, manual, StructureSchema.From<Order>("orders") })
        foreach (int size in sizes)
        {
            var lines = Enumerable.Range(0, size).Select(i => new Line(i)).ToArray();
            var children = schema.Read(new(lines)).Root.Children.Single().Children;
            int[] boundaries = [0, 1, 62, 63, 64, 65, 128, 16383, 16384, 16385, 262143, 262144, size - 1];
            var slots = boundaries.Where(i => i < size).Distinct().ToArray();
            Require(children.Count == size && lines.All(line => line.Reads == 0));
            var failures = new ConcurrentDictionary<int, Exception>();
            Parallel.For(0, 16, start =>
            {
                for (int i = 0; i < slots.Length; i++)
                {
                    int slot = slots[(i + start) % slots.Length];
                    try
                    {
                        var value = children[slot].Children.Single().Value;
                        int? expected = slot % 2 == 0 ? null : slot;
                        Require(!Line.Fails(slot) && Equals(value, expected));
                    }
                    catch (FormatException e)
                    {
                        Require(Line.Fails(slot) && ReferenceEquals(e, failures.GetOrAdd(slot, e)));
                    }
                }
            });
            Require(slots.All(i => lines[i].Reads == 1) && lines.Sum(line => line.Reads) == slots.Length);
        }
    }

    private enum Mode { Unused, Retained, Generated, Reflection, WithRules }

    private static void UnloadModels()
    {
        foreach (var mode in Enum.GetValues<Mode>())
        {
            var (context, type, retained) = RunInIsolatedContext(mode);
            for (int i = 0; i < 20 && (context.IsAlive || type.IsAlive); i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                if (retained is not null) break;
            }
            Require(mode == Mode.Retained ? type.IsAlive : !context.IsAlive && !type.IsAlive);
            GC.KeepAlive(retained);
        }
    }

    // 呼び出し元のローカル変数で型を保持しないよう、組み込み時の処理をメソッドに分ける。
    // Keep setup in a separate method so the caller's locals cannot keep the type alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference, WeakReference, Type?) RunInIsolatedContext(Mode mode)
    {
        var context = new AssemblyLoadContext("orders", isCollectible: true);
        try
        {
            var app = context.LoadFromAssemblyPath(Assembly.GetExecutingAssembly().Location);
            var model = app.GetType(typeof(Dispatch).FullName!, throwOnError: true)!;
            if (mode is not (Mode.Unused or Mode.Retained))
            {
                var entry = app.GetType(typeof(EvaluationLifetime).FullName!, throwOnError: true)!
                    .GetMethod(nameof(Inspect), BindingFlags.NonPublic | BindingFlags.Static)!;
                // 読み込み先では同名の Mode が別の型になるため、int で渡す。
                // Pass an int because the other load context has its own Mode type.
                Require(entry.Invoke(null, [(int)mode]) is 1);
            }
            return (new(context), new(model), mode == Mode.Retained ? model : null);
        }
        finally { context.Unload(); }
    }

    private static int Inspect(int mode)
    {
        Require(AssemblyLoadContext.GetLoadContext(typeof(StructureSchema).Assembly) == AssemblyLoadContext.Default);
        var schema = (Mode)mode switch
        {
            Mode.Generated => Dispatch.StructureSchema,
            Mode.Reflection => StructureSchema.From<Dispatch>("dispatch"),
            Mode.WithRules => StructureSchema.From<Dispatch>("dispatch", rules =>
                rules.For<Parcel>().Member(x => x.State).Include()),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        var result = schema.Compare(new([new(1, State.Pending)]), new([new(1, State.Ready)]));
        _ = result.RenderMarkdown();
        return result.Changes.Count();
    }

    private static void Require(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}

[GenerateStructureSchema("dispatch")]
internal sealed record Dispatch(Parcel[] Parcels);
internal enum State { Pending, Ready }
internal sealed record Parcel([property: StructureSchemaKey] int Id, State State);
