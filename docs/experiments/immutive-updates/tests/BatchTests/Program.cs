using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.Updates;
using Immutive.Invariants;

namespace BatchTests;

[GenerateInvariantFactory]
public sealed partial class Reading
{
    public string Sensor { get; }
    [Range(0, 50)] public int Value { get; }
}

public partial struct Changes
{
    [GenerateUpdates]
    public static (string Name, int Amount) Fields(Reading r) => (r.Sensor, r.Value);
}

internal static class Tests
{
    private static int count;
    private static void Assert(bool condition, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        ++count;
        if (!condition) throw new InvalidOperationException($"Assertion failed at line {line}");
    }

    private static void Throws<T>(Action f) where T : Exception
    {
        try { f(); }
        catch (T) { count++; return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    public static void Main()
    {
        static Changes Set(int amount) { Changes c = default; c.SetAmount(amount); return c; }
        var a = Reading.Create("A", 2);
        var b = Reading.Create("B", 4);
        var c = Reading.Create("C", 8);
        ImmutableArray<Reading> rows = [a,b,c];
        int reads = 0;
        var batch = new UpdateBatch<string,Reading,Changes>(r => { reads++; return r.Sensor; }, StringComparer.OrdinalIgnoreCase);
        Throws<ArgumentException>(() => batch.Check(default));
        Assert(batch.TryApply(rows, out var same, out var clean) && same == rows && clean.Count == 0 && reads == 0);
        Assert(!batch.TryGet("a", out var absent) && absent.IsEmpty);
        Throws<ArgumentNullException>(() => default(Changes).TryApply(null!, out _, out _));
        batch.Set("a", Set(0));
        Assert(batch.Check(rows).Count == 0 && reads == 4);
        Assert(batch.TryApply(rows, out var next, out _) && reads == 5);
        Assert(next[0].Value == 0 && rows[0].Value == 2 && next != rows && ReferenceEquals(next[1], b));
        Assert(batch.TryGet("A", out var copy) && copy.HasAmount);
        copy.SetAmount(9);
        Assert(batch.TryGet("a", out var saved) && saved.GetAmount(a) == 0);
        batch.Set("A", copy);
        Assert(batch.Count == 1 && batch.TryApply(rows, out next, out _) && next[0].Value == 9);
        Assert(batch.TryApply([c,b,a], out next, out _) && next[2].Value == 9 && ReferenceEquals(next[0], c));
        Assert(!batch.TryApply([b,c], out var missing, out var failures) &&
            failures is [{Kind: UpdateProblemKind.MissingKey}] && missing.Length == 2);
        Assert(!batch.TryApply([a,b,Reading.Create("a",5)], out _, out failures) &&
            failures is [{Kind: UpdateProblemKind.DuplicateKey}]);
        Assert(batch.Check([a,b,b]).Count == 0); // only targeted keys require unique matches
        batch.Set("B", Set(-1));
        batch.Set("C", Set(51));
        Assert(!batch.TryApply(rows, out next, out failures) && next == rows && failures.Count == 2 &&
            failures.All(p => p.Kind == UpdateProblemKind.Invalid && p.Failure is {Path:"",Violations.Count:1}));
        Assert(failures.Select(p => p.Key).Order().SequenceEqual(["B","C"]));
        Assert(batch.Count == 3 && batch.Remove("b") && !batch.Remove("b"));
        batch.Set("C", default);
        Assert(batch.Count == 1 && batch.Check(rows).Count == 0);
        batch.TryGet("a", out var rename); rename.SetName("D"); batch.Set("a", rename);
        Assert(!batch.TryApply(rows, out next, out failures) && next == rows &&
            failures is [{Kind:UpdateProblemKind.KeyChanged,Failure:null}]);
        rename.ClearName(); batch.Set("a", rename);
        Assert(batch.TryApply(rows, out next, out _) && next[0].Sensor == "A");
        batch.Clear();
        Assert(batch.Count == 0 && batch.TryApply(rows, out next, out _) && next == rows);

        batch.SetName("A", "wrong");
        batch.SetAmount("A", 14);
        Assert(batch.TryGet("a", out var staged) && staged.HasName && staged.HasAmount);
        Assert(!batch.TryApply(rows, out _, out _));
        batch.ClearName("a");
        Assert(batch.TryApply(rows, out next, out _) && next[0].Value == 14);
        batch.ClearAmount("A");
        batch.ClearAmount("unknown");
        Assert(batch.Count == 0);

        // An interrupted reindex must not poison the previous source's cached positions.
        bool fail = false;
        var guarded = new UpdateBatch<string,Reading,Changes>(r =>
            fail && r.Sensor == "B" ? throw new ApplicationException() : r.Sensor);
        guarded.Set("A", Set(10));
        Assert(guarded.Check(rows).Count == 0);
        fail = true;
        Throws<ApplicationException>(() => guarded.Check([c,a,b]));
        fail = false;
        Assert(guarded.TryApply(rows, out next, out _) && next[0].Value == 10 && next[1].Sensor == "B");
        UpdateBatch<string,Reading,Changes>? reentrant = null;
        reentrant = new(r => { reentrant!.Clear(); return r.Sensor; });
        reentrant.Set("A", Set(0));
        Throws<InvalidOperationException>(() => reentrant.Check(rows));
        reentrant.Clear();
        Assert(reentrant.Count == 0);
        Console.WriteLine($"Batch checks passed: {count}");
        BatchComparison.Run();
    }
}
