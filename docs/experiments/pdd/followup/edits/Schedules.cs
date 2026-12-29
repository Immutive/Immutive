using System.Collections.Immutable;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

[GenerateStructureSchema("plan"), GenerateStructureEdits]
internal sealed record Plan(int Close, ImmutableArray<Job> Jobs)
{
    [StructureRule(nameof(Close), nameof(Jobs), Code = "Late")]
    private static bool OnTime(int close, ImmutableArray<Job> jobs) => jobs.All(j => j.End <= close);
}
internal sealed record Job([property: StructureSchemaKey] int Id, int End);

internal static class Schedules
{
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
    }

    // The reference reports every late key in current row order, including after a move.
    private static int[] Late(Plan x) => x.Jobs.Where(j => j.End > x.Close).Select(j => j.Id).ToArray();
    private static IEnumerable<ImmutableArray<Job>> Rows(ImmutableArray<Job> rows)
    {
        yield return rows;
        foreach (int id in new[] { 1, 2, 3 })
        {
            if (rows.Any(j => j.Id == id)) continue;
            foreach (int end in new[] { 32, 35 })
                foreach (var next in Rows(rows.Add(new(id, end)))) yield return next;
        }
    }

    internal static async Task CheckAsync()
    {
        var plans = Rows([]).SelectMany(rows => new[] { new Plan(32, rows), new Plan(35, rows) }).ToArray();
        Check(plans.Length == 158, "schedule domain");
        var schema = Plan.StructureSchema;
        var original = new Plan(35, [new(1, 32), new(2, 32), new(3, 32), new(4, 32)]);
        int rejected = 0, saved = 0, deferred = 0;
        foreach (var p in plans)
        {
            bool valid = Late(p).Length == 0;
            Check(schema.Validate(p).IsValid == valid, "snapshot rule");
            var edit = schema.BeginEdit(original);
            edit.EnableHistory(20);
            var jobs = edit.Fields.Jobs;
            edit.Fields.Close.Set(p.Close);
            foreach (var row in original.Jobs)
                if (!p.Jobs.Any(j => j.Id == row.Id)) jobs.Remove(row.Id);
            int i = 0;
            foreach (var row in p.Jobs)
            {
                jobs.ByKey(row.Id).End.Set(row.End);
                jobs.Move(row.Id, i++);
            }
            bool DraftMatches(int close) => edit.Fields.Close.Value == close &&
                jobs.Keys().Select(k => new Job(k, jobs.ByKey(k).End.Value)).SequenceEqual(p.Jobs);
            Check(DraftMatches(p.Close), "draft order");
            bool preview = edit.Validation!.IsValid;
            Check(edit.TryBuild(out var built, out _) && built.Close == p.Close && built.Jobs.SequenceEqual(p.Jobs),
                "the draft can be materialized even when commit should fail");
            Check(schema.Validate(built!).IsValid == valid, "complete preview of built candidate");
            int calls = 0;
            Task<Plan?> Save(Plan value, CancellationToken _)
            {
                calls++;
                Check(value.Jobs.SequenceEqual(p.Jobs) && value.Close == (valid ? p.Close : 35), "saved wrong candidate");
                return Task.FromResult<Plan?>(value);
            }
            Check(await edit.CommitAsync(Save) == valid, "commit verdict");
            if (!valid)
            {
                rejected++;
                if (preview) deferred++;
                Check(calls == 0 && ReferenceEquals(edit.Original, original) && DraftMatches(p.Close), "lost draft");
                Check(edit.Validation!.Issues is [{ Code: "Late", Targets: ["$/Close", "$/Jobs"] }], "rule attribution");
                edit.Fields.Close.Set(35);
                Check(edit.Undo() && DraftMatches(32) && edit.Redo() && DraftMatches(35), "repair history");
                Check(await edit.CommitAsync(Save), "retry");
            }
            Check(calls == 1 && !edit.HasChanges && edit.Original.Jobs.SequenceEqual(p.Jobs), "save once");
            saved += calls;
        }
        Check(deferred == rejected && rejected > 0, "a clean preview is insufficient");
        var partial = schema.BeginEdit(original);
        Check(!partial.Fields.Close.SetInput("-", _ => (false, 0)) &&
              !await partial.CommitAsync((_, _) => throw new Exception("saved invalid text")) &&
              ReferenceEquals(partial.Original, original), "invalid text");
        Console.WriteLine($"schedules={plans.Length} builtPreviewMismatches=0 cleanPreviewThenRejected={deferred} repaired={rejected} saved={saved} invalidTextBlocked=1");
        CheckReuse(plans);
    }

    private static void CheckReuse(Plan[] plans)
    {
        int full = 0, incremental = 0, aggregateHits = 0, wrongKeys = 0, deltas = 0, staleParent = 0;
        foreach (var x in plans)
        {
            var oldBad = Late(x);
            var prior = x.Jobs.ToDictionary(j => j.Id, j => j.End);
            foreach (var y in plans)
            {
                int[] expected = Late(y);
                full += y.Jobs.Length;
                var diff = Plan.StructureSchema.Compare(x, y).Changes.ToArray();
                deltas += diff.Length;
                bool all = diff.Any(d => d.Kind == StructureChangeKind.Modified && d.Path.Count == 1);
                var dirty = diff.Where(d => d.Kind is StructureChangeKind.Added or StructureChangeKind.Modified &&
                                           d.Path.Count > 1).Select(d => (int)d.Path[1].Key!).ToHashSet();
                var actual = new List<int>();
                foreach (var job in y.Jobs)
                {
                    bool evaluate = all || dirty.Contains(job.Id);
                    Check(evaluate == (x.Close != y.Close || !prior.TryGetValue(job.Id, out var end) || end != job.End),
                          "invalidated different inputs");
                    if (evaluate) incremental++;
                    if (!dirty.Contains(job.Id) && oldBad.Contains(job.Id) != (job.End > y.Close)) staleParent++;
                    if (evaluate ? job.End > y.Close : oldBad.Contains(job.Id)) actual.Add(job.Id);
                }
                Check(expected.SequenceEqual(actual), "incremental diagnostics");
                if (x.Close == y.Close && x.Jobs.Length == y.Jobs.Length &&
                    x.Jobs.Sum(j => j.End) == y.Jobs.Sum(j => j.End) &&
                    x.Jobs.Select(j => j.End).DefaultIfEmpty().Max() == y.Jobs.Select(j => j.End).DefaultIfEmpty().Max())
                {
                    aggregateHits++;
                    if (!oldBad.SequenceEqual(expected)) wrongKeys++;
                }
            }
        }
        Check(incremental < full && wrongKeys > 0 && staleParent > 0, "reuse controls");
        Console.WriteLine($"reuse pairs={plans.Length * plans.Length} changes={deltas} fullRows={full} reevaluated={incremental} wrongKeys=0 omittedParentWrongRows={staleParent} aggregateHits={aggregateHits} aggregateWrongKeys={wrongKeys}");
    }
}
