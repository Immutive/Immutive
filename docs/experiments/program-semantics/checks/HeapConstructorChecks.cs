using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

// #626, issuecomment-8272617379. Binding and IL inspection only. C# §12.8.17.2.1
// allocates and zeroes the object before invoking the constructor (§12.6.6).
// In IL, argument evaluation precedes newobj. Both perform field stores last.
internal static class HeapConstructorChecks
{
    private const string Source = """
        public sealed class Cell
        {
            public int Value;
            public Pack Saved;
        }
        public sealed class Pack
        {
            public readonly int Left;
            public int Right;
            public readonly Cell Owner;
            public readonly int[] Items;
            public Pack(int left, int right, Cell owner, int[] items) : base()
            {
                Right = left;
                this.Owner = owner;
                Left = left;
                Items = items;
                Right = right;
            }
        }
        public sealed class Pair
        {
            public readonly Pack First;
            public readonly Pack Second;
            public Pair(Pack first, Pack second)
            {
                First = first;
                Second = second;
            }
        }
        public static class Factory
        {
            public static Pack Make(int x, int y, Cell c, int[] items) => new Pack(x, y, c, items);
            static int Bump(Cell c)
            {
                c.Value = checked(c.Value + 1);
                return c.Value;
            }
            public static Pack Order(Cell a, Cell b, int[] data) =>
                new Pack(right: Bump(a), left: Bump(b), owner: a, items: data);
            public static Pack Capture(Cell c) => new Pack(c.Value, Bump(c), c, null);
            public static Pair Nested(Cell a, Cell b, int[] data) =>
                new Pair(new Pack(1, 2, a, data), new Pack(3, 4, b, null));
            public static Pair Twins(int x, Cell c, int[] data)
            {
                var first = Make(x, x, c, data);
                var second = Make(x, x, c, data);
                first.Right = 7;
                return new Pair(first, second);
            }
            public static Cell Owner(Cell c) => Make(1, 2, c, null).Owner;
            public static int Borrow(Cell a, Cell b, int[] data)
            {
                var pack = Make(1, 2, a, data);
                pack.Owner.Value = 19;
                pack.Items[0] = 23;
                return b.Value;
            }
            public static int Publish(Cell a, Cell b, int[] data)
            {
                a.Saved = Make(1, 2, b, data);
                return b.Value;
            }
            public static int Drop(Cell a, Cell b, int[] data)
            {
                a.Saved = Make(1, 2, b, data);
                a.Saved = null;
                return b.Value;
            }
        }
        """;

    private const string Client = """
        public static class Use
        {
            public static Pack Make(int x, int y, Cell c, int[] items) => Factory.Make(x, y, c, items);
            public static Pack Order(Cell a, Cell b, int[] data) => Factory.Order(a, b, data);
            public static Pack Capture(Cell c) => Factory.Capture(c);
            public static Pair Nested(Cell a, Cell b, int[] data) => Factory.Nested(a, b, data);
            public static Pair Twins(int x, Cell c, int[] data) => Factory.Twins(x, c, data);
            public static Cell Owner(Cell c) => Factory.Owner(c);
            public static int Borrow(Cell a, Cell b, int[] data) => Factory.Borrow(a, b, data);
            public static int Publish(Cell a, Cell b, int[] data) => Factory.Publish(a, b, data);
            public static int Drop(Cell a, Cell b, int[] data) => Factory.Drop(a, b, data);
        }
        """;

    private const string NullFault = nameof(NullReferenceException);
    private const string Overflow = nameof(OverflowException);
    private static HeapLocation Value(int id) => HeapLocation.Field(id, "Value");
    private static HeapLocation Arg(int ordinal) => HeapLocation.Argument(ordinal);
    private static HeapValue Link(int id) => id == 0 ? Null : Ref(id);

    private static CSharpCompilation Compile(string name, string code, params MetadataReference[] references) =>
        CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(code, path: name + ".cs")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. references],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static byte[] Emit(CSharpCompilation source, OptimizationLevel level)
    {
        using var stream = new MemoryStream();
        var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    internal static void Run()
    {
        var source = Compile("Packs", Source);
        Check(new AnalysisSession(source), "C#", "Factory.", sourceFactory: true);
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = Emit(source, level);
            var client = Compile("Client", Client, MetadataReference.CreateFromImage(image));
            Check(new AnalysisSession(implementation: image), level.ToString(), "Factory.", sourceFactory: false);
            Check(new AnalysisSession(client, image), "mixed " + level, "Use.", sourceFactory: false);
        }
        Negative();
        Console.WriteLine("Passed constructor argument order, store origins, borrowed references and escaping objects.");
    }

    private readonly record struct Access(HeapLocation Place, bool Write, HeapValue Value, HeapLocation Origin);

    private static void Stores(HeapResult r, string label, List<Access> prefix,
        int a, int b, int owner, int items, HeapLocation left, HeapLocation right, int ownerArg, int itemsArg)
    {
        Require(r.Outcome == HeapOutcome.Returned && r.Allocated.Length == 1 &&
            r.Escaped.SequenceEqual(r.Allocated) && r.ReturnValue == Ref(r.Allocated[0]) &&
            r.ReturnDependencies.IsEmpty, $"{label}: {r.Reason ?? r.Exception ?? "expected fresh result"}");
        int id = r.Allocated[0];
        Access Store(string field, HeapValue value, HeapLocation origin) =>
            new(HeapLocation.Field(id, field), true, value, origin);
        Access[] expected = [.. prefix, Store("Right", Int(a), left), Store("Owner", Link(owner), Arg(ownerArg)),
            Store("Left", Int(a), left), Store("Items", Link(items), Arg(itemsArg)), Store("Right", Int(b), right)];
        Trace(r, expected, prefix.Count, label);
        Require(r.After.Field(id, "Left") == Int(a) && r.After.Field(id, "Right") == Int(b) &&
            r.After.Field(id, "Owner") == Link(owner) && r.After.Field(id, "Items") == Link(items),
            label + " wrong final fields");
    }

    private static void Trace(HeapResult r, IReadOnlyList<Access> expected, int external, string label)
    {
        Require(r.Effects.Length == expected.Count, label + " access count");
        for (int i = 0; i < expected.Count; i++)
        {
            var e = r.Effects[i];
            var want = expected[i];
            Require(e.Location == want.Place && e.Write == want.Write && e.Value == want.Value &&
                e.External == (i < external) && e.DataDependencies.SequenceEqual([want.Origin]) &&
                !string.IsNullOrWhiteSpace(e.Site), $"{label} access {i} expected {want}, got {e}");
        }
    }

    private static HeapState Cells(int x, int y) =>
        new HeapState().Object(1, "Cell").Object(2, "Cell").Array(3, 41, 99)
            .Field(1, "Value", Int(x)).Field(2, "Value", Int(y)).Field(1, "Saved", Null);

    private static void Check(AnalysisSession session, string route, string owner, bool sourceFactory)
    {
        HeapSummary Get(string name)
        {
            var s = session.AnalyzeHeap(owner + name);
            Require(s.Complete, $"{route} {name}: {s.Reason}");
            return s;
        }
        var input = Cells(41, 41);
        var make = Get("Make");
        var readOwner = Get("Owner");
        foreach (int cell in new[] { 0, 1 })
        {
            foreach (int array in new[] { 0, 3 })
            {
                var r = make.Evaluate(input, Int(int.MinValue), Int(17), Link(cell), Link(array));
                Stores(r, $"{route} Make({cell},{array})", [], int.MinValue, 17, cell, array, Arg(0), Arg(1), 2, 3);
            }
            var value = readOwner.Evaluate(input, Link(cell));
            Require(value.Outcome == HeapOutcome.Returned && value.ReturnValue == Link(cell) &&
                value.ReturnDependencies.SequenceEqual([Arg(0)]) && value.Escaped.IsEmpty,
                $"{route} borrowed owner {cell}: {value.Reason}");
        }

        Order(Get("Order"), route, sourceFactory);
        Nested(Get("Nested").Evaluate(input, Ref(1), Ref(2), Ref(3)), route, sourceFactory);
        var capture = Get("Capture").Evaluate(input, Ref(1));
        Require(capture.Outcome == HeapOutcome.Returned && capture.Allocated.Length == 1 &&
            capture.After.Field(capture.Allocated[0], "Left") == Int(41) &&
            capture.After.Field(capture.Allocated[0], "Right") == Int(42) &&
            capture.After.Field(1, "Value") == Int(42), route + " first argument read too late");
        var twins = Get("Twins").Evaluate(input, Int(41), Ref(1), Ref(3));
        Require(twins.Outcome == HeapOutcome.Returned && twins.Allocated.Length == 3 &&
            twins.Allocated.Distinct().Count() == 3 && twins.Escaped.ToHashSet().SetEquals(twins.Allocated) &&
            twins.Effects.All(e => !e.External), $"{route} independent allocations: {twins.Reason}");
        int pair = twins.ReturnValue!.Value.ObjectId;
        int first = twins.After.Field(pair, "First").ObjectId;
        int second = twins.After.Field(pair, "Second").ObjectId;
        Require(first != second && twins.After.Field(first, "Right") == Int(7) &&
            twins.After.Field(second, "Right") == Int(41) &&
            new[] { first, second }.All(id => twins.After.Field(id, "Owner") == Ref(1) &&
                twins.After.Field(id, "Items") == Ref(3)), route + " independent wrappers sharing inputs");

        var borrow = Get("Borrow");
        foreach (int b in new[] { 1, 2 })
        {
            var r = borrow.Evaluate(input, Ref(1), Ref(b), Ref(3));
            Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == Int(b == 1 ? 19 : 41) &&
                r.After.Field(1, "Value") == Int(19) && r.After.Element(3, 0) == 23 && r.After.Element(3, 1) == 99 &&
                r.Escaped.IsEmpty && r.Effects.Where(e => e.Write && e.External).Select(e => e.Location)
                    .SequenceEqual([Value(1), HeapLocation.Element(3, 0)]), route + " borrowed object and array");
        }

        // A null assignment destination blocks the RHS under our C# reading.
        // stfld in the compiled factory instead follows a successful Make.
        var noTarget = Get("Publish").Evaluate(input, Null, Ref(1), Ref(3));
        Require(noTarget.Exception == NullFault && noTarget.Escaped.IsEmpty &&
            noTarget.Allocated.Length == (sourceFactory ? 0 : 1) &&
            noTarget.Effects.Length == (sourceFactory ? 0 : 5) &&
            noTarget.Effects.All(e => e.Write && !e.External), route + " allocation before failed stfld");
        foreach (string name in new[] { "Publish", "Drop" })
        {
            var r = Get(name).Evaluate(input, Ref(1), Null, Ref(3));
            Require(r.Exception == NullFault && r.Allocated.Length == 1 &&
                r.After.Field(1, "Saved") == (name == "Drop" ? Null : Ref(r.Allocated[0])) &&
                (name == "Drop" ? r.Escaped.IsEmpty : r.Escaped.SequenceEqual(r.Allocated)),
                $"{route} {name} exceptional escape: {r.Reason}");
        }
    }

    private static void Nested(HeapResult r, string route, bool sourceFactory)
    {
        Require(r.Outcome == HeapOutcome.Returned && r.Allocated.Distinct().Count() == 3 &&
            r.Allocated.Length == 3 && r.Escaped.ToHashSet().SetEquals(r.Allocated),
            $"{route} nested allocation: {r.Reason}");
        int pair = r.Allocated[sourceFactory ? 0 : 2];
        int first = r.Allocated[sourceFactory ? 1 : 0];
        int second = r.Allocated[sourceFactory ? 2 : 1];
        Require(r.ReturnValue == Ref(pair) && r.After.Field(pair, "First") == Ref(first) &&
            r.After.Field(pair, "Second") == Ref(second), route + " allocation order");
        Require(r.After.Field(first, "Left") == Int(1) && r.After.Field(first, "Right") == Int(2) &&
            r.After.Field(first, "Owner") == Ref(1) && r.After.Field(first, "Items") == Ref(3) &&
            r.After.Field(second, "Left") == Int(3) && r.After.Field(second, "Right") == Int(4) &&
            r.After.Field(second, "Owner") == Ref(2) && r.After.Field(second, "Items") == Null,
            route + " nested arguments");
        // Allocation order differs, but the two argument constructors always
        // store their fields before the outer constructor stores its fields.
        Require(r.Effects.All(e => e.Write && !e.External) &&
            r.Effects.Select(e => e.Location.ObjectId).SequenceEqual(
                [first, first, first, first, first, second, second, second, second, second, pair, pair]),
            route + " nested store order");
    }

    private static void Order(HeapSummary summary, string route, bool sourceFactory)
    {
        int[] values = [41, int.MaxValue - 1, int.MaxValue];
        int[] ids = [0, 1, 2];
        foreach (int x in values)
        foreach (int y in values)
        foreach (int a in ids)
        foreach (int b in ids)
        {
            string label = $"{route} Order({a},{b}) values={x},{y}";
            int[] after = [0, x, y];
            var effects = new List<Access>();
            string? error = null;
            // "right" is evaluated first, even though it is the second
            // formal. On alias, its value is frozen before "left" runs.
            int right = 0, left = 0;
            foreach (int id in new[] { a, b })
            {
                if (id == 0) { error = NullFault; break; }
                effects.Add(new(Value(id), false, Int(after[id]), Value(id)));
                if (after[id] == int.MaxValue) { error = Overflow; break; }
                after[id]++;
                effects.Add(new(Value(id), true, Int(after[id]), Value(id)));
                effects.Add(new(Value(id), false, Int(after[id]), Value(id)));
                if (effects.Count == 3) right = after[id];
                else left = after[id];
            }

            var r = summary.Evaluate(Cells(x, y), Link(a), Link(b), Ref(3));
            Require(r.Complete && r.Exception == error && r.After.Field(1, "Value") == Int(after[1]) &&
                r.After.Field(2, "Value") == Int(after[2]), $"{label}: {r.Reason ?? r.Exception}");
            if (error == null)
                Stores(r, label, effects, left, right, a, 3, Value(b), Value(a), 0, 2);
            else
            {
                Require(r.ReturnValue == null && r.Escaped.IsEmpty && r.Allocated.Length == (sourceFactory ? 1 : 0),
                    label + " allocation or escape on argument failure");
                if (sourceFactory)
                {
                    int id = r.Allocated[0];
                    Require(r.After.Int32Field(id, "Left") == 0 && r.After.Int32Field(id, "Right") == 0 &&
                        r.After.ReferenceField(id, "Owner") == Null && r.After.ReferenceField(id, "Items") == Null,
                        label + " argument failure must leave default fields");
                }
                Trace(r, effects, effects.Count, label);
            }
        }
    }

    private static void Negative()
    {
        var code = Compile("Limits", """
            sealed class Derived
            {
                public int Value;
                public Derived(int x) { Value = x + 1; }
            }
            sealed class Foreign
            {
                public int Value;
                public Foreign(Foreign other, int x) { other.Value = x; }
            }
            sealed class Delegating
            {
                public int Value;
                public Delegating(int x, int y) { Value = x; }
                public Delegating(int x) : this(x, x) { }
            }
            sealed class Hidden
            {
                public int Extra = 17;
                public int Value;
                public Hidden(int x) { Value = x; }
            }
            sealed class Called
            {
                public int Value;
                public Called(int x) { Value = Copy(x); }
                static int Copy(int x) => x;
            }
            static class Limits
            {
                static Derived Compute(int x) => new Derived(x);
                static Foreign Other(Foreign c, int x) => new Foreign(c, x);
                static Delegating Chain(int x) => new Delegating(x);
                static Hidden Initializer(int x) => new Hidden(x);
                static Called Invoke(int x) => new Called(x);
            }
            """);
        foreach (var session in new[] { new AnalysisSession(code),
            new AnalysisSession(implementation: Emit(code, OptimizationLevel.Debug)),
            new AnalysisSession(implementation: Emit(code, OptimizationLevel.Release)) })
        foreach (string name in new[] { "Compute", "Other", "Chain", "Initializer", "Invoke" })
        {
            var result = session.AnalyzeHeap("Limits." + name);
            Require(!result.Complete && !string.IsNullOrWhiteSpace(result.Reason), "accepted constructor " + name);
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
