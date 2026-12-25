using ConfigurationEditor;

namespace HistoryStudy;

internal enum Source { Edit, Rename, Import, Same, Mixed }

// Only serialized input survives between circuits. No trace holds a Settings or any of its children.
internal sealed class Trace
{
    internal Source Source { get; }
    internal int Count { get; }
    internal int Rows { get; }
    internal int Gap { get; }
    internal byte[][] Files { get; }

    internal Trace(Source source, int rows, int gap, int count)
    {
        (Source, Rows, Gap, Count) = (source, rows, gap, count);
        int variants = source == Source.Mixed ? 28 : source is Source.Edit or Source.Rename ? 1 : gap == 0 ? count : gap;
        Files = new byte[variants][];
        for (int i = 0; i < variants; i++)
        {
            var draft = new Draft(new(i % 64 + 1, 64), [.. Enumerable.Range(1, rows)
                .Select(id => new QueueRule(id, Label(id, gap == 0 ? i : 0, rows), 1))]);
            Files[i] = Documents.Export(Settings.Accept(draft)!);
        }
    }

    internal static string Label(int id, int version, int rows) =>
        $"Queue-{id}-{version}".PadRight(rows == 32 ? 40 : 12, 'x');

    internal static IEnumerable<Trace> Prefixes() =>
        Enumerable.Range(1, 7).Select(i => new Trace(Source.Mixed, 32, -1, i * 16));

    internal static IEnumerable<Trace> FollowUp()
    {
        yield return new(Source.Mixed, 32, -1, 128);
        foreach (var t in All())
            if (t.Rows == 32 && t.Gap is 2 or 8 or 20 or 21 && t.Source is Source.Edit or Source.Import)
                yield return t;
    }

    internal static IEnumerable<Trace> All()
    {
        foreach (var source in new[] { Source.Edit, Source.Import })
        {
            foreach (int gap in new[] { 2, 8, 20, 21, 22, 64 })
                yield return new(source, 32, gap, 128);
            yield return new(source, 2, 2, 128);
        }
        yield return new(Source.Rename, 32, 2, 128);
        yield return new(Source.Same, 32, 2, 128);
        foreach (int n in new[] { 8, 21, 64, 128, 256 }) yield return new(Source.Import, 32, 0, n);
    }
}

// One serial stream per circuit, always validate before attempting reuse.
internal sealed class Replay(Mode mode)
{
    internal readonly Revisions Book = new();
    private Cache? cache = mode == Mode.Off ? null : new Cache(mode);
    internal int Hits { get; private set; }
    internal int SameReferences { get; private set; }
    internal int Entries => cache?.Entries ?? 0;
    internal void Drop() => cache = null;

    internal bool Save(Settings? value, bool imported)
    {
        if (value == null) return false;
        if (cache == null) return Book.Apply(value);
        if (value == Book.Current) return false; // keep redo and don't advance the cache
        var result = cache.Resolve(value, imported, out bool found);
        if (found)
        {
            if (ReferenceEquals(result, value)) SameReferences++;
            else Hits++;
        }
        return Book.Apply(result);
    }

    private void Mixed(Trace trace)
    {
        // Each file is followed by one successful minimum-only edit.
        ReadOnlySpan<int> order = [0,1,0,2,0,3,1,4,5,6,7,8,9,10,0,11,
                                   12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27];
        for (int i = 0; i < trace.Count / 2; i++)
        {
            if (i > 0 && i % 4 == 0)
            {
                Book.Move(-1);
                if (Save(Settings.Accept(Book.Current.Edit()), false) || !Book.CanRedo)
                    throw new InvalidOperationException("no-op invalidated redo");
                if (i % 8 != 0) Book.Move(1); // otherwise branch from the older revision
            }
            int id = order[i % order.Length];
            if (!Save(Documents.Import(trace.Files[id]), true) || Book.CanRedo)
                throw new InvalidOperationException("import");
            var edit = Draft.StructureSchema.BeginEdit(Book.Current.Edit());
            edit.EnableHistory(40);
            edit.Fields.Pool.Minimum.Set(id + 33);
            if (!edit.CommitAsync((draft, _) => Task.FromResult(
                    Save(Settings.Accept(draft), false) ? draft : null)).GetAwaiter().GetResult())
                throw new InvalidOperationException("edit");
        }
    }

    internal static Replay Run(Trace t, Mode mode)
    {
        var run = new Replay(mode);
        if (t.Source == Source.Mixed)
        {
            run.Mixed(t);
            return run;
        }
        var start = Documents.Import(t.Files[0])!;
        if (!run.Save(start, true)) throw new InvalidOperationException("seed");
        if (t.Source is Source.Import or Source.Same)
        {
            var other = t.Source == Source.Same ? Documents.Import(t.Files[1]) : null;
            for (int i = 1; i < t.Count; i++)
            {
                var value = t.Source == Source.Same
                    ? (i % 2 == 0 ? start : other)
                    : Documents.Import(t.Files[i % t.Files.Length]);
                if (!run.Save(value, t.Source == Source.Import)) throw new InvalidOperationException("load");
            }
        }
        else
        {
            var edit = Draft.StructureSchema.BeginEdit(start.Edit());
            edit.EnableHistory(40);
            Task<Draft?> Commit(Draft draft, CancellationToken _) =>
                Task.FromResult(run.Save(Settings.Accept(draft), false) ? draft : null);
            for (int i = 1; i < t.Count; i++)
            {
                if (t.Source == Source.Edit) edit.Fields.Pool.Minimum.Set(i % t.Gap + 1);
                else edit.Fields.Queues.ByKey(1).Name.Set(Trace.Label(1, i % t.Gap, t.Rows));
                if (!edit.CommitAsync(Commit).GetAwaiter().GetResult())
                    throw new InvalidOperationException("commit");
            }
        }
        return run; // Keep saved history and its cache, not a UI session or input graph.
    }
}
