using System.Diagnostics;
using System.Globalization;
using Immutive.StructuralView.Editing;

namespace ConfigurationEditor;

// Ordinary .NET. The immutable input is already a usable snapshot. Only accepted
// values can be constructed, and ordered content equality includes the queue IDs.
internal sealed record PlainSettings
{
    private readonly Draft data;
    public int Allocated { get; }

    private PlainSettings(Draft draft, int allocated) => (data, Allocated) = (draft, allocated);

    private static bool ValidName(string? text)
    {
        if (text is not { Length: >= 1 and <= 40 } || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))
            return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsControl(text[i])) return false;
            if (!char.IsSurrogate(text[i])) continue;
            if (!char.IsSurrogatePair(text, i)) return false;
            i++;
        }
        return true;
    }

    public static PlainSettings? Accept(Draft? draft)
    {
        if (draft?.Pool is not { } p || draft.Queues.IsDefaultOrEmpty || draft.Queues.Length > 32 ||
            p.Minimum < 1 || p.Minimum > p.Capacity || p.Capacity > 64) return null;
        var ids = new HashSet<int>(draft.Queues.Length);
        int sum = 0;
        foreach (var row in draft.Queues)
        {
            if (row is null || row.Id < 1 || !ids.Add(row.Id) || !ValidName(row.Name) || row.Slots is < 1 or > 64)
                return null;
            sum += row.Slots;
        }
        return sum > p.Capacity ? null : new(draft, sum);
    }

    public Draft Edit() => data;

    public bool Equals(PlainSettings? other) =>
        other is not null && data.Pool == other.data.Pool &&
        (data.Queues == other.data.Queues || data.Queues.AsSpan().SequenceEqual(other.data.Queues.AsSpan()));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(data.Pool);
        foreach (var row in data.Queues) hash.Add(row);
        return hash.ToHashCode();
    }
}

// Run explicitly with --compare. This checks the publication boundary, not UI throughput.
internal static class Comparison
{
    private static Draft Sample(int count) =>
        new(new(1, 64), [.. Enumerable.Range(1, count).Select(i => new QueueRule(i, $"Queue {i}", 1))]);

    private static bool Same(Draft a, Draft b) =>
        a.Pool == b.Pool && a.Queues.Select(q => (q.Id, q.Name, q.Slots))
            .SequenceEqual(b.Queues.Select(q => (q.Id, q.Name, q.Slots)));

    private static int Verify()
    {
        int cases = 0;
        void Check(Draft? input, bool expected)
        {
            cases++;
            var plain = PlainSettings.Accept(input);
            var app = Settings.Accept(input);
            if ((plain is not null) != expected || (app is not null) != expected)
                throw new InvalidOperationException($"Acceptance case {cases}");
            if (!expected) return;
            long total = input!.Queues.Sum(q => (long)q.Slots);
            if (plain!.Allocated != total || app!.Pool.Allocated != total ||
                !Same(input, plain.Edit()) || !Same(input, app.Edit()))
                throw new InvalidOperationException($"Snapshot case {cases}");
        }

        var start = Sample(2);
        Check(null, false);
        Check(start with { Pool = null! }, false);
        Check(start with { Queues = default }, false);
        Check(start with { Queues = [null!] }, false);
        foreach (int count in new[] { 0, 1, 2, 31, 32, 33 })
            Check(Sample(count), count is > 0 and <= 32);
        foreach (int id in new[] { int.MinValue, 0, 1, 2, int.MaxValue })
            Check(start with { Queues = [start.Queues[0], new(id, "Q", 1)] }, id > 1);

        foreach (var (name, valid) in new (string?, bool)[]
        {
            (null, false), ("", false), (" ", false), (" A", false), ("A\u3000", false),
            ("A\nB", false), ("A B", true), ("日本語", true), ("\uD800", false), ("\uDC00", false),
            (new string('x', 40), true), (new string('x', 41), false),
            (new string('x', 38) + "🚀", true), (new string('x', 39) + "🚀", false)
        })
            Check(start with { Queues = [new(1, name!, 1)] }, valid);

        // Independent interval oracle. Two rows, first uses one slot. The minimum
        // bounds capacity and is independent of how many slots are currently assigned.
        int[] edges = [int.MinValue, 0, 1, 2, 63, 64, 65, int.MaxValue];
        foreach (int minimum in edges)
        foreach (int capacity in edges)
        foreach (int slots in edges)
        {
            bool valid = minimum >= 1 && slots >= 1 && Math.Max(minimum, 1L + slots) <= capacity && capacity <= 64;
            Check(new(new(minimum, capacity), [new(1, "A", 1), new(2, "B", slots)]), valid);
        }
        Check(new(new(1, 64), [new(1, "A", 64)]), true);

        foreach (var candidate in new[]
        {
            Sample(2), start with { Pool = new(2, 64) }, start with { Pool = new(1, 63) },
            start with { Queues = [.. start.Queues.Reverse()] },
            start with { Queues = [start.Queues[0], new(3, "Queue 2", 1)] },
            start with { Queues = [start.Queues[0], new(2, "Renamed", 1)] },
            start with { Queues = [start.Queues[0], new(2, "Queue 2", 2)] }
        })
        {
            cases++;
            var a = PlainSettings.Accept(start)!;
            var b = PlainSettings.Accept(candidate)!;
            var x = Settings.Accept(start)!;
            var y = Settings.Accept(candidate)!;
            bool same = Same(start, candidate);
            if ((a == b) != same || (x == y) != same ||
                (same && (a.GetHashCode() != b.GetHashCode() || x.GetHashCode() != y.GetHashCode())))
                throw new InvalidOperationException($"Equality case {cases}");
        }
        return cases;
    }

    private static (double Ns, double Bytes) Batch(Func<object> operation, int iterations)
    {
        object? result = null;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < iterations; i++) result = operation();
        long elapsed = Stopwatch.GetTimestamp() - start;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        GC.KeepAlive(result);
        return (elapsed * (1e9 / Stopwatch.Frequency) / iterations, (double)allocated / iterations);
    }

    // Inputs and prior state stay alive. Count only additional reachable output.
    private static double Live(Func<object> operation)
    {
        var retained = new object[16384];
        long before = GC.GetTotalMemory(true);
        for (int i = 0; i < retained.Length; i++) retained[i] = operation();
        long bytes = GC.GetTotalMemory(true) - before;
        GC.KeepAlive(retained);
        GC.KeepAlive(operation);
        return (double)bytes / retained.Length;
    }

    private static object Publish<T>(T current, T? candidate) where T : class, IEquatable<T> =>
        candidate is null || current.Equals(candidate) ? current : candidate;

    internal static void Snapshots()
    {
        Console.Error.WriteLine($"Acceptance and equality cases passed: {Verify()}");
        Console.WriteLine("rows,changes,mode,round,ns,bytes,shared");
        foreach (int n in new[] { 2, Settings.MaxRows })
        foreach (int count in new[] { 0, 1, Math.Min(n, 8) })
        {
            var current = Settings.Accept(Sample(n))!;
            var input = current.Edit();
            var edit = Draft.StructureSchema.BeginEdit(input);
            edit.Batch(f =>
            {
                for (int id = 1; id <= count; id++) f.Queues.ByKey(id).Slots.Set(2);
            });
            if (!edit.TryBuild(out var candidate, out _) || candidate.Pool != input.Pool ||
                Settings.Accept(candidate)?.Pool.Allocated != n + count)
                throw new InvalidOperationException("Batch allocation");
            SnapshotComparison.Run(input, current.Queues, count,
                () => edit.TryBuild(out var draft, out var error) ? draft : throw error!,
                d => d.Queues, q => q.Id, q => q with { Slots = 2 }, d => Settings.Accept(d)!.Queues);
            if (current.Pool.Allocated != n) throw new InvalidOperationException("Previous allocation");
        }
    }

    public static void Run()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.WriteLine($"Acceptance and equality cases passed: {Verify()}");
        Console.WriteLine("rows,scenario,model,ns,allocated_B,retained_B");
        foreach (int n in new[] { 2, 32 })
        {
            var initial = Sample(n);
            var equal = Sample(n);
            var changed = equal with { Queues = equal.Queues.SetItem(n - 1, new(n, "Renamed", 1)) };
            var invalid = equal with { Pool = new(1, n - 1) };
            var plain = PlainSettings.Accept(initial)!;
            var app = Settings.Accept(initial)!;
            foreach (var (title, input) in new[] { ("equal", equal), ("changed", changed), ("invalid", invalid) })
            {
                var baseline = PlainSettings.Accept(input);
                var tested = Settings.Accept(input);
                if ((baseline is null) != (title == "invalid") || (tested is null) != (title == "invalid") ||
                    (plain == baseline) != (title == "equal") || (app == tested) != (title == "equal"))
                    throw new InvalidOperationException(title);
                Compare(n, title, () => Publish(plain, PlainSettings.Accept(input)), () => Publish(app, Settings.Accept(input)));
            }
            if (!Same(changed, PlainSettings.Accept(changed)!.Edit()) || !Same(changed, Settings.Accept(changed)!.Edit()))
                throw new InvalidOperationException("Round trip");
            Compare(n, "roundtrip", () => PlainSettings.Accept(changed)!.Edit(), () => Settings.Accept(changed)!.Edit());
        }
        CompareEditor();
    }

    // Same generated session, domain rules and JSON. Only repeat work with identical outputs.
    private static void CompareEditor()
    {
        Console.WriteLine("rows,scenario,mode,ns,allocated_B,draft_conversions,pool_errors");
        foreach (int rows in new[] { 2, 32 })
        {
            var input = Sample(rows) with { Queues = [.. Enumerable.Range(1, rows)
                .Select(i => new QueueRule(i, $"Queue {i}", 2))] };
            var value = Settings.Accept(input)!;
            int conversions = 0;
            int errors = 0;
            byte[] Export(bool reuse)
            {
                if (reuse) return Documents.Export(value);
                var draft = value.Edit();
                conversions++;
                return Documents.Serialize(draft.Pool, draft.Queues);
            }
            if (!Export(false).AsSpan().SequenceEqual(Export(true))) throw new InvalidOperationException("Export");
            Measure("export", Export);

            var edit = Draft.StructureSchema.BeginEdit(input);
            bool reusePool = false;
            (DraftRules.Inputs Key, EditProblem[] Diagnostics)? last = null;
            IEnumerable<EditProblem> CheckPool(DraftStructureEditing.Fields1 pool, DraftRules.Inputs input)
            {
                if (reusePool && last is { } hit && hit.Key == input) return hit.Diagnostics;
                // Every operation checks below that each fresh pass produced exactly one error.
                errors++;
                var diagnostics = DraftRules.PoolProblems(pool, input);
                if (!reusePool) return diagnostics;
                last = (input, diagnostics.ToArray());
                return last.Value.Diagnostics;
            }
            edit.ValidateWith(f => DraftRules.Validate(f, false, CheckPool));
            int limit = 2 * rows - 1;
            object Preview(bool reuse)
            {
                // Alternate two different limits, each exceeded by the total alone.
                reusePool = reuse;
                edit.Fields.Pool.Capacity.Set(limit);
                limit = limit == 2 * rows - 1 ? 2 * rows - 2 : 2 * rows - 1;
                var first = edit.Problems.Single();
                var second = edit.Problems.Single();
                if (first != second) throw new InvalidOperationException("Repeated diagnostic");
                return second;
            }
            var expected = Preview(false);
            limit = 2 * rows - 1;
            if (!expected.Equals(Preview(true))) throw new InvalidOperationException("Pool diagnostic");
            Measure("change-and-read-twice", Preview);

            void Measure(string operation, Func<bool, object> run)
            {
                Func<object>[] modes = [() => run(false), () => run(true)];
                var samples = new List<(double Ns, double Bytes)>[] { [], [] };
                const int iterations = 512;
                foreach (var mode in modes) Batch(mode, iterations);
                for (int round = 0; round < 10; round++)
                for (int i = 0; i < 2; i++)
                {
                    int mode = (round + i) % 2;
                    conversions = errors = 0;
                    samples[mode].Add(Batch(modes[mode], iterations));
                    if (conversions != (operation == "export" && mode == 0 ? iterations : 0) ||
                        errors != (operation == "export" ? 0 : (2 - mode) * iterations))
                        throw new InvalidOperationException("Unexpected repeated work");
                    if (round == 9)
                    {
                        double ns = samples[mode].Select(x => x.Ns).Order().Skip(4).Take(2).Average();
                        double bytes = samples[mode].Average(x => x.Bytes);
                        Console.WriteLine($"{rows},{operation},{(mode == 0 ? "repeat" : "reuse")},{ns:F2},{bytes:F2},{conversions / iterations},{errors / iterations}");
                    }
                }
            }
        }
    }

    private static void Compare(int rows, string title, Func<object> plain, Func<object> app)
    {
        int iterations = rows == 2 ? 65536 : 8192;
        Func<object>[] operations = [plain, app];
        var samples = new List<(double Ns, double Bytes)>[] { [], [] };
        foreach (var operation in operations) Batch(operation, 4096);
        for (int round = 0; round < 10; round++)
        for (int i = 0; i < 2; i++)
        {
            int index = (round + i) % 2;
            samples[index].Add(Batch(operations[index], iterations));
        }
        for (int i = 0; i < 2; i++)
        {
            double time = samples[i].Select(x => x.Ns).Order().Skip(4).Take(2).Average();
            double bytes = samples[i].Average(x => x.Bytes);
            double live = Enumerable.Range(0, 3).Select(_ => Live(operations[i])).Order().ElementAt(1);
            Console.WriteLine($"{rows},{title},{(i == 0 ? "dotnet" : "immutive")},{time:F2},{bytes:F2},{live:F2}");
        }
    }
}
