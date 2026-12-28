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
        CheckSharedIndex(rows);
        CheckFolds(rows);
        CheckUpperBounds(rows);
        Console.WriteLine($"Batch checks passed: {count}");
        BatchComparison.Run();
    }

    private static void CheckUpperBounds(ImmutableArray<Reading> rows)
    {
        Throws<ArgumentException>(() => new UpperBoundIndex<Reading, int>(default, r => r.Value));
        Throws<ArgumentException>(() => new UpperBoundIndex<Reading, string>(rows, _ => null!));
        var empty = ImmutableArray<Reading>.Empty;
        Assert(new UpperBoundIndex<Reading, int>(empty, _ => throw new Exception()).Above(empty, 0).IsEmpty);

        // Repeated values on both sides of zero. Compare positions, independent of index order.
        var source = Enumerable.Range(0, 257).Select(i => Reading.Create($"S{i}", i * 11 % 17)).ToImmutableArray();
        var reads = new Dictionary<Reading, int>();
        var index = new UpperBoundIndex<Reading, int>(source, row =>
        {
            reads[row] = reads.GetValueOrDefault(row) + 1;
            return row.Value - 8;
        });
        Assert(source.All(row => reads.GetValueOrDefault(row) == 1));
        foreach (var bound in new[] { int.MinValue, -8, -1, 0, 7, 8, int.MaxValue, 0 })
        {
            var expected = Enumerable.Range(0, source.Length).Where(i => source[i].Value - 8 > bound);
            Assert(index.Above(source, bound).ToArray().Order().SequenceEqual(expected));
        }
        var copy = source.ToArray().ToImmutableArray();
        Throws<ArgumentException>(() => index.Above(copy, 0));
        Throws<ArgumentException>(() => index.Above(source.Reverse().ToImmutableArray(), 0));
        Throws<ArgumentException>(() => index.Above(default, 0));
        Assert(source.All(row => reads[row] == 1));

        var start = new DateOnly(2028, 2, 25);
        var dates = new UpperBoundIndex<Reading, DateOnly>(rows, r => start.AddDays(r.Value));
        Assert(dates.Above(rows, new DateOnly(2028, 2, 29)).SequenceEqual([2]));
    }

    private struct ReadingTotal : IChangeFold<Reading, Changes>
    {
        public int Sum, Count;
        public bool Interrupt;

        public void Add(Reading original, Changes edit)
        {
            if (Interrupt && original.Sensor == "B") throw new ApplicationException();
            Sum += edit.GetAmount(original) - original.Value;
            Count++;
        }
    }

    private static void CheckFolds(ImmutableArray<Reading> rows)
    {
        var seed = new ReadingTotal { Sum = rows.Sum(r => r.Value) };
        var comparer = StringComparer.OrdinalIgnoreCase;
        var scan = new UpdateBatch<string, Reading, Changes>(r => r.Sensor, comparer);
        var index = new RowIndex<string, Reading>(r => r.Sensor, comparer);
        foreach (var batch in new[] { scan, index.CreateBatch<Changes>() })
        {
            Throws<ArgumentException>(() => batch.TryFold(default, seed, out _));
            Assert(batch.TryFold(rows, seed, out var total) && total is { Count: 0, Sum: 14 });
            batch.SetAmount("a", 50);
            batch.SetAmount("A", 7);
            batch.SetAmount("B", 51);
            batch.SetAmount("C", 10);
            batch.ClearAmount("c");
            // A fold sees the final edits even though B fails its factory.
            Assert(batch.TryFold(rows, seed, out total) && total is { Count: 2, Sum: 66 });
            Assert(batch.Check(rows) is [{ Key: "B", Kind: UpdateProblemKind.Invalid }]);
            batch.SetAmount("B", 6);

            // Never leak the partial total for A when B is missing or ambiguous.
            Assert(!batch.TryFold([rows[0], rows[2]], seed, out total) && total is { Count: 0, Sum: 14 });
            Assert(!batch.TryFold([..rows, Reading.Create("b", 3)], seed, out total) && total is { Count: 0, Sum: 14 });
            Throws<ApplicationException>(() => batch.TryFold(rows, new ReadingTotal { Interrupt = true }, out _));
            Assert(batch.TryFold(rows, seed, out total) && total is { Count: 2, Sum: 21 });
            Assert(seed is { Count: 0, Sum: 14 } && rows[0].Value == 2 && rows[1].Value == 4);

            Throws<InvalidOperationException>(() =>
            {
                var reader = batch.ReadChanges(rows);
                batch.SetAmount("a", 8); // Overwrite an existing entry without changing dictionary size.
                reader.MoveNext();
            });
            ImmutableArray<Reading> moved = [Reading.Create("B", 1), rows[2], Reading.Create("A", 4)];
            Throws<InvalidOperationException>(() =>
            {
                var reader = batch.ReadChanges(rows);
                batch.Check(moved);
                reader.MoveNext();
            });
            var changedSeed = new ReadingTotal { Sum = moved.Sum(r => r.Value) };
            Assert(batch.TryFold(moved, changedSeed, out total) && total is { Count: 2, Sum: 22 });
        }
    }

    private static void CheckSharedIndex(ImmutableArray<Reading> rows)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        int reads = 0;
        bool interrupt = false;
        var index = new RowIndex<string, Reading>(r =>
        {
            reads++;
            if (interrupt && r.Sensor == "B") throw new ApplicationException();
            return r.Sensor;
        }, comparer);

        var first = index.CreateBatch<Changes>();
        Assert(first.Check(rows).Count == 0 && reads == 0);
        first.SetAmount("a", 11);
        Assert(first.Check(rows).Count == 0 && reads == rows.Length + 1);

        // Even a previously untargeted sensor in a new batch needs only the replacement key check.
        var second = index.CreateBatch<Changes>();
        second.SetAmount("c", 12);
        Assert(second.TryApply(rows, out var next, out _) && reads == rows.Length + 2);
        Assert(next[2].Value == 12 && ReferenceEquals(next[0], rows[0]) && rows[2].Value == 8);
        second.Remove("C");
        second.SetAmount("b", 13);
        Assert(second.TryApply(rows, out next, out _) && next[1].Value == 13 && reads == rows.Length + 3);

        index.Clear();
        reads = 0;
        var fresh = index.CreateBatch<Changes>();
        fresh.SetAmount("a", 14);
        Assert(fresh.Check(rows).Count == 0 && reads == rows.Length + 1);
        fresh.Clear();
        fresh.SetAmount("a", 14);
        Assert(fresh.Check(rows).Count == 0 && reads == rows.Length + 2);

        // A failed rebuild has seen A at position 1. That must never affect the old array.
        ImmutableArray<Reading> moved = [rows[2], rows[0], rows[1]];
        interrupt = true;
        Throws<ApplicationException>(() => fresh.Check(moved));
        interrupt = false;
        var retry = index.CreateBatch<Changes>();
        retry.SetAmount("A", 15);
        Assert(retry.TryApply(rows, out next, out _) && next[0].Value == 15 && ReferenceEquals(next[1], rows[1]));
        Assert(fresh.TryApply(moved, out next, out _) && next[1].Value == 14 && ReferenceEquals(next[0], rows[2]));
        Assert(first.TryApply(rows, out next, out _) && next[0].Value == 11 && rows[0].Value == 2);

        RowIndex<string, Reading>? recursive = null;
        recursive = new(r => { recursive!.Clear(); return r.Sensor; });
        var interrupted = recursive.CreateBatch<Changes>();
        interrupted.SetAmount("a", 5);
        Throws<InvalidOperationException>(() => interrupted.Check(rows));
        recursive.Clear();

        // Both paths must ignore unrelated duplicates and reject the whole batch on a bad target.
        ImmutableArray<Reading> ambiguous = [rows[0], Reading.Create("a", 9), rows[1]];
        var scan = new UpdateBatch<string, Reading, Changes>(r => r.Sensor, comparer);
        foreach (var batch in new[] { scan, index.CreateBatch<Changes>() })
        {
            batch.SetAmount("b", 16);
            Assert(batch.TryApply(ambiguous, out next, out _) && next[2].Value == 16);
            batch.SetAmount("a", 17);
            batch.SetAmount("missing", 18);
            Assert(!batch.TryApply(ambiguous, out next, out var problems) && next == ambiguous);
            Assert(problems.Count == 2 &&
                problems.Any(p => p.Key == "a" && p.Kind == UpdateProblemKind.DuplicateKey) &&
                problems.Any(p => p.Key == "missing" && p.Kind == UpdateProblemKind.MissingKey));
            batch.Clear();
            batch.SetName("b", "D");
            Assert(!batch.TryApply(rows, out next, out problems) && next == rows &&
                problems is [{ Kind: UpdateProblemKind.KeyChanged }]);
            batch.SetName("B", "b");
            Assert(batch.TryApply(rows, out next, out _) && next[1].Sensor == "b" && rows[1].Sensor == "B");
        }
    }
}
