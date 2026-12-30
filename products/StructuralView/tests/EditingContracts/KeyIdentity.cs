using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Reflection.Metadata;
using EditingDomain;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

internal static class KeyIdentity
{
    internal static async Task Check()
    {
        await CheckIndexedRows();
        var first = new DateTime(2026, 12, 20, 12, 0, 0, 1);
        var second = first.AddTicks(1);
        var schema = DatedRun.StructureSchema;
        var invalid = new DatedRun([new(first, 0), new(second, 0)]);
        var snapshot = schema.Validate(invalid);
        var paths = snapshot.Issues.SelectMany(i => i.Paths).ToHashSet();
        if (paths.Count != 2 || snapshot.Issues.SelectMany(i => i.Targets).Distinct().Count() != 2 ||
            !paths.SetEquals(schema.Read(invalid).Values.Where(v => v.Path.LastSegment?.MemberId == "Amount")
                .Select(v => v.Path)))
            throw new Exception("Timestamp paths differ between reading and validation");
        var edit = schema.BeginEdit(invalid);
        if (edit.Problems.Select(p => p.Target).Distinct().Count() != 2 ||
            !paths.SetEquals(edit.Validation!.Issues.SelectMany(i => i.Paths)))
            throw new Exception("Each timestamp must identify a separate field");
        var rows = edit.Fields.Rows;
        rows.Move(first, 1);
        rows.ByKey(first).Amount.Set(1);
        if (edit.Problems.Count != 1 || !edit.Validation!.Issues.Single().Paths.Single()
            .Equals(StructurePath.Root.AppendMember("Rows").AppendKey(second).AppendMember("Amount")))
            throw new Exception("Editing one timestamp changed another row");
        if (await edit.CommitAsync((_, _) => throw new Exception("Saved invalid rows")))
            throw new Exception("Accepted an invalid timestamp row");
        rows.ByKey(second).Amount.Set(2);
        if (!await edit.CommitAsync((value, _) => Task.FromResult<DatedRun?>(value)))
            throw new Exception("Valid timestamp rows blocked");
    }

    private static async Task CheckIndexedRows()
    {
        static void Reject<E>(Action action) where E : Exception
        {
            try { action(); }
            catch (E) { return; }
            throw new Exception("Expected " + typeof(E).Name);
        }
        static EditField<int> Time(EditScope<SampleTime> row) =>
            row.Field(1, "Milliseconds", row.Original.Milliseconds);
        static EditRows<int, SampleTime, EditField<int>> Bind(EditScope<TimingLog> scope,
            ImmutableArray<SampleTime> original, Func<SampleTime, int> key) =>
            scope.IndexedRows(0, "Samples", original, key, Time,
                row => row.Original with { Milliseconds = Time(row).Value }, (0, "Id"));

        int reads = 0;
        Func<SampleTime, int> byId = s => { reads++; return s.Id; };
        var samples = Enumerable.Range(0, 16).Select(i => new SampleTime(2 * i - 15, i)).ToImmutableArray();
        var schema = TimingLog.StructureSchema;
        EditSession<TimingLog, EditScope<TimingLog>> Start() =>
            new(schema, schema, new(samples, ""), s => s, s => s.Original with
            {
                Samples = [.. Bind(s, s.Original.Samples, byId).Build()]
            });
        var edit = Start();
        var rows = Bind(edit.Fields, samples, byId);
        var first = rows.ByKey(-15);
        if (first.Value != 0 || reads != samples.Length)
            throw new Exception("Initial lookup must check the whole original once");
        _ = rows.ByKey(15);
        reads = 0;
        if (Bind(edit.Fields, samples, byId).ByKey(-1).Value != 7 ||
            reads != (MetadataUpdater.IsSupported ? samples.Length : 0))
            throw new Exception("Rebinding the same table did not honor index eligibility");
        Reject<KeyNotFoundException>(() => rows.ByKey(0));
        Reject<KeyNotFoundException>(() => rows.ByKey(int.MaxValue));

        // The same slot can see a different projection or a different backing array.
        if (Bind(edit.Fields, samples, s => -s.Id).ByKey(-15).Value != 15)
            throw new Exception("Reused positions across selectors");
        _ = rows.ByKey(-15);
        _ = rows.ByKey(15);
        if (Bind(edit.Fields, samples.Reverse().ToImmutableArray(), byId).ByKey(-15).Value != 0)
            throw new Exception("Reused positions across snapshots");
        var sparse = Bind(edit.Fields, samples.SetItem(0, new(int.MinValue, 0))
            .SetItem(15, new(int.MaxValue, 15)), byId);
        if (sparse.ByKey(int.MinValue).Value != 0 || sparse.ByKey(int.MaxValue).Value != 15)
            throw new Exception("Key span overflow");
        Reject<KeyNotFoundException>(() => sparse.ByKey(0));

        // Break the stride without changing the span to exercise the position array limits.
        // A new binding on each read rules out the old per-handle dictionary.
        foreach (var (size, stride, eligible) in new[] { (15, 1, false), (16, 9, false),
            (8192, 2, true), (8192, 3, false), (8193, 1, false) })
        {
            var table = Enumerable.Range(0, size).Select(i =>
                new SampleTime(i * stride + (stride > 1 && i == 5 ? 1 : 0), i)).ToImmutableArray();
            int Read() => Bind(edit.Fields, table, byId).ByKey(stride).Value;
            _ = Read();
            _ = Read();
            reads = 0;
            if (Read() != 1 || reads != (eligible && !MetadataUpdater.IsSupported ? 0 : size))
                throw new Exception("Unexpected row index boundary");
        }

        // Fifteen steps of 286331153 cover the entire signed int range in either direction.
        foreach (var (start, stride, size, absent) in new[] { (0, 1, 15, -1), (-8, 1, 16, 8),
            (int.MinValue, 1, 16, int.MaxValue), (int.MaxValue - 15, 1, 16, int.MinValue),
            (int.MinValue, 286331153, 16, int.MinValue + 1), (int.MaxValue, -286331153, 16, int.MaxValue - 1),
            (37, -1, 16, 38), (1, 1, 8192, 0), (-12, 2, 8192, -11), (12, -9, 8192, 11), (1, 3, 8193, 0) })
        {
            var table = Enumerable.Range(0, size).Select(i =>
                new SampleTime(checked((int)(start + (long)i * stride)), i)).ToImmutableArray();
            int Read(int id) => Bind(edit.Fields, table, byId).ByKey(id).Value;
            reads = 0;
            if (Read(start) != 0 || reads != size)
                throw new Exception("Uniformly spaced keys must be verified exactly once on first lookup");
            reads = 0;
            if (Read(table[^1].Id) != size - 1 || Read(table[7].Id) != 7)
                throw new Exception("Incorrect position for uniformly spaced keys");
            Reject<KeyNotFoundException>(() => Read(absent));
            if (reads != (size is < 16 or > 8192 || MetadataUpdater.IsSupported ? 3 * size : 0))
                throw new Exception($"Unexpected rescans for {size} keys with stride {stride}");
        }

        // The endpoints and span are identical for all three arrays. Only the interior differs.
        var ordered = Enumerable.Range(0, 16).Select(i => new SampleTime(int.MinValue + i, i)).ToImmutableArray();
        var swapped = ordered.SetItem(3, new(ordered[9].Id, 3)).SetItem(9, new(ordered[3].Id, 9));
        var gap = ordered.SetItem(3, new(ordered[9].Id, 3));
        int Lookup(ImmutableArray<SampleTime> table, int id) => Bind(edit.Fields, table, byId).ByKey(id).Value;
        _ = Lookup(ordered, int.MinValue);
        _ = Lookup(swapped, int.MinValue);
        if (Lookup(swapped, ordered[3].Id) != 9 || Lookup(swapped, ordered[9].Id) != 3)
            throw new Exception("Interior permutation mistaken for consecutive keys");
        _ = Lookup(gap, int.MinValue);
        Reject<KeyNotFoundException>(() => Lookup(gap, ordered[3].Id));
        Reject<InvalidOperationException>(() => Lookup(gap, ordered[9].Id));
        var irregular = samples.SetItem(6, new(0, 6));
        _ = Lookup(irregular, -15);
        if (Lookup(irregular, 0) != 6) throw new Exception("Missed an interior change to a stride of two");
        Reject<KeyNotFoundException>(() => Lookup(irregular, samples[6].Id));
        var constant = Enumerable.Repeat(samples[0], 16).ToImmutableArray();
        Reject<KeyNotFoundException>(() => Lookup(constant, 0));
        Reject<InvalidOperationException>(() => Lookup(constant, samples[0].Id));

        var parallel = Start();
        Func<SampleTime, int> key = s => s.Id;
        foreach (var table in new[] { samples, swapped })
        {
            _ = Bind(parallel.Fields, table, key).ByKey(table[0].Id);
            Parallel.For(0, 256, i =>
            {
                int position = i % table.Length;
                if (Bind(parallel.Fields, table, key).ByKey(table[position].Id).Value != position)
                    throw new Exception("Partially published original positions");
            });
        }

        var duplicate = samples.SetItem(1, samples[0]);
        var malformed = Bind(edit.Fields, duplicate.SetItem(15, null!), byId);
        Reject<InvalidOperationException>(() => malformed.ByKey(-15));
        Reject<NullReferenceException>(() => malformed.ByKey(-11));
        var repeated = Bind(edit.Fields, duplicate, byId);
        _ = repeated.ByKey(-11);
        _ = repeated.ByKey(15);
        Reject<InvalidOperationException>(() => repeated.ByKey(-15));

        edit.EnableHistory(8);
        first.SetInput("?", _ => (false, 0));
        _ = rows.ByKey(15);
        if (rows.ByKey(-15).TryGetInputValue(out _) || !edit.HasInvalidInput)
            throw new Exception("Cached a previous input instead of its original position");
        first.Set(42);
        rows.Move(-15, 15);
        rows.Remove(-15);
        Reject<InvalidOperationException>(() => rows.Add(samples[0]));
        if (!edit.Undo() || rows.ByKey(-15).Value != 42 || Bind(Start().Fields, samples, byId).ByKey(-15).Value != 0)
            throw new Exception("Undo or another draft lost row identity");
        rows.Add(new(0, 50));
        if (rows.ByKey(0).Value != 50 || !await edit.CommitAsync((value, _) => Task.FromResult<TimingLog?>(value)) ||
            edit.Original.Samples[15] != new SampleTime(-15, 42) ||
            Bind(edit.Fields, edit.Original.Samples, byId).ByKey(0).Value != 50)
            throw new Exception("Moved or added rows lost after commit");
        Reject<InvalidOperationException>(() => first.Set(99));
    }
}

[GenerateStructureSchema("DatedRun"), GenerateStructureEdits]
internal sealed record DatedRun(ImmutableArray<DatedRow> Rows);
internal sealed record DatedRow([property: StructureSchemaKey] DateTime Id,
    [property: Range(1, 9)] int Amount);
