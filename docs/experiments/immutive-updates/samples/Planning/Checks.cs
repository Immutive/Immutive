namespace Demo;

internal static class Checks
{
    public static void Run()
    {
        int n = 0;
        void Assert(bool ok)
        {
            n++;
            if (!ok) throw new InvalidOperationException($"Grid check {n} failed.");
        }
        var plan = Plan.Sample();
        var a = plan.Teams[0];
        static GridDraft Read(params Change[] updates) => GridDraft.Read(updates);
        var tooMany = Read(new Change(1,1,"workers","3"));
        var errors = plan.Check(tooMany);
        Assert(errors.Count == 4 && errors.All(e => e.Team == 1) &&
            errors.Count(e => e.Field == "workers") == 3 && errors.Any(e => e.Field == "limit" && e.Job == 0));
        Assert(plan.TryCommit(tooMany, out var commitIssues) == null && errors.SequenceEqual(commitIssues));

        // Prove the delta path actually ran. Equivalence alone would also
        // pass if every request silently fell back to the full scan.
        var totals = new PlanTotals(plan, ValidationMode.Delta);
        var diagnostics = new List<Problem>();
        Assert(totals.TryValidate(plan, tooMany, diagnostics) && diagnostics.SequenceEqual(errors));
        diagnostics.Clear();
        var correctedLimit = Read(new(1,1,"workers","3"), new(1,0,"limit","7"));
        Assert(totals.TryValidate(plan, correctedLimit, diagnostics) && diagnostics.Count == 0);
        Assert(totals.TryValidate(plan, Read(new(2,3,"end","45"), new(0,0,"close","45")), diagnostics));
        Assert(!totals.TryValidate(plan, Read(new Change(0,0,"close","39")), diagnostics));
        var lateAndOver = Read(new(1,1,"workers","3"), new(2,3,"end","45"));
        Assert(!totals.TryValidate(plan, lateAndOver, diagnostics) && diagnostics.Count == 0);
        Assert(plan.Check(lateAndOver, totals).SequenceEqual(plan.Check(lateAndOver)));
        Assert(!totals.TryValidate(Plan.Sample(), tooMany, diagnostics));
        // A time-only edit must not rebuild any indexes when published. A
        // simultaneous job correction invalidates just that team's array.
        var many = Plan.ForParentComparison();
        var deadlines = new PlanTotals(many, ValidationMode.Parent);
        var shorten = Read(new Change(0,0,"close","40"));
        Assert(deadlines.TryValidate(many, shorten, diagnostics) && diagnostics.Count == 6);
        Assert(deadlines.PreparedTeams == 8 && diagnostics.SequenceEqual(many.Check(shorten)));
        var earlier = many.TryCommit(Read(new Change(0,0,"close","55")), out _, deadlines)!;
        var reused = deadlines.ForNextVersion(earlier)!;
        Assert(reused.PreparedTeams == 8);
        var adjusted = earlier.TryCommit(Read(new(0,0,"close","40"), new(1,3,"end","40"),
            new(1,65,"end","40"), new(1,96,"end","40")), out _, reused)!;
        var updated = reused.ForNextVersion(adjusted)!;
        Assert(updated.PreparedTeams == 7);
        diagnostics.Clear();
        Assert(updated.TryValidate(adjusted, Read(new Change(0,0,"close","39")), diagnostics) &&
            updated.PreparedTeams == 8 && diagnostics.Count == 6);

        var batch = new GridDraft();
        JobChanges first = default, second = default;
        first.SetWorkers(3);
        second.SetWorkers(2);
        batch.SetRow(new(new(1), new(1)), first);
        batch.SetRow(new(new(1), new(2)), second);
        var next = plan.TryCommit(batch, out var clean)!;
        Assert(clean.Count == 0 && next.Teams[0].Jobs[0].Workers == 3 && next.Teams[0].Jobs[1].Workers == 2);
        Assert(a.Jobs[0].Workers == 2 && a.Jobs[1].Workers == 3);
        Assert(ReferenceEquals(next.Teams[1], plan.Teams[1]) && ReferenceEquals(a.Jobs[2], next.Teams[0].Jobs[2]));
        Assert(ReferenceEquals(a.Jobs[0].Window, next.Teams[0].Jobs[0].Window));
        Assert(next.Teams[1].Jobs[0].Workers == 1);

        // GetRow returns a copy. Merge a second column, then remove columns independently.
        var key = new RowKey(new(1), new(1));
        var revised = batch.GetRow(key);
        revised.SetStart(3);
        batch.SetRow(key, revised);
        var merged = plan.TryCommit(batch, out _)!.Teams[0].Jobs[0];
        Assert(merged.Window.Start == 3 && merged.Workers == 3);
        revised.ClearStart();
        batch.SetRow(key, revised);
        Assert(ReferenceEquals(plan.TryCommit(batch, out _)!.Teams[0].Jobs[0].Window, a.Jobs[0].Window));
        revised.ClearWorkers();
        batch.SetRow(key, revised);
        Assert(batch.GetRow(key).IsEmpty && batch.Jobs(key.Team)?.Count == 1);

        var unknown = Read(new(1,1,"workers","-"), new(1,2,"workers","4"), new(2,3,"start","45"));
        errors = plan.Check(unknown);
        Assert(errors.Count == 3 && errors.Count(e => e.Team == 1) == 1 && errors.All(e => e.Field != "limit"));
        Assert(plan.TryCommit(unknown, out _) == null);
        Assert(plan.Check(Read(new(1,1,"workers","1"), new(1,2,"workers","4"))).Count == 0);
        Assert(plan.Check(Read(new(2,3,"end","-"), new(0,0,"close","35"))).Count == 1);
        Assert(plan.Check(Read(new(2,3,"end","-"), new(2,3,"start","45"))).Count == 1);
        Assert(plan.Check(Read(new(2,3,"start","45"), new(2,3,"end","-"))).Count == 1);
        Assert(plan.Check(Read(new(2,3,"end","15"), new(2,3,"start","-"))).Count == 1);
        var partial = Read(new(2,3,"start","-"), new(2,3,"end","45"), new(2,3,"workers","0"));
        var partialErrors = plan.Check(partial);
        Assert(partialErrors.Select(e => e.Field).Order().SequenceEqual(["close","end","start","workers"]));
        Assert(plan.TryCommit(partial, out var blocked) == null && partialErrors.SequenceEqual(blocked));

        var beyond = Read(new Change(2,3,"end","45"));
        Assert(plan.Check(beyond).Select(e => e.Field).Order().SequenceEqual(["close","end"]));
        var moved = plan.TryCommit(Read(new(2,3,"start","42"), new(2,3,"end","45"), new(0,0,"close","45")), out _)!;
        Assert(moved.Close == 45 && moved.Teams[1].Jobs[2].Window.Start == 42 && moved.Teams[1].Jobs[2].Window.End == 45);
        Assert(moved.Teams[1].Jobs[2].Workers == 1 && ReferenceEquals(moved.Teams[0], a));
        Assert(plan.TryCommit(Read(new(1,1,"workers","3"),new(1,0,"limit","7")),out _)!.Teams[0].Limit == 7);
        Assert(plan.TryCommit(Read(new Change(1,4,"workers","1")),out var missing) is null &&
            missing is [{ Team: 1, Job: 4, Field: "plan" }]);
        Assert(plan.TryCommit(Read(new Change(8,0,"limit","5")),out _) is null);
        Assert(plan.TryCommit(Read(new Change(0,0,"close","61")),out _) is null);
        Assert(plan.TryCommit(Read(new(1,1,"workers","1"), new(2,3,"end","12")),out _) is null && a.Jobs[0].Workers == 2);
        Assert(ReferenceEquals(plan.TryCommit(new GridDraft(), out _),plan));
        // Differential check of selective preview and full commit across parents.
        var stores = new StoreChecks(plan);
        int samples = 0;
        foreach (string? w1 in new string?[] {null, "-", "1", "3", "0", "100"})
        foreach (string? w2 in new string?[] {null, "-", "3", "4"})
        foreach (string? end in new string?[] {null, "-", "29", "40", "50", "65"})
        foreach (string? close in new string?[] {null, "-", "32", "45", "61"})
        foreach (string? limit in new string?[] {null, "-", "4", "7"})
        {
            var edits = new List<Change>();
            if (w1 != null) edits.Add(new(1,1,"workers",w1));
            if (w2 != null) edits.Add(new(2,1,"workers",w2));
            if (end != null) edits.Add(new(2,3,"end",end));
            if (close != null) edits.Add(new(0,0,"close",close));
            if (limit != null) edits.Add(new(1,0,"limit",limit));
            var inputs = edits.ToArray();
            var draft = GridDraft.Read(inputs);
            var problems = plan.Check(draft);
            var candidate = plan.TryCommit(draft, out var full);
            var preview = stores.Submit(new Request(1, inputs), commit: false);
            if (!problems.SequenceEqual(full) || (candidate != null) != (problems.Count == 0) ||
                preview.Conflict || preview.Ok != (candidate != null) || !preview.Errors.SequenceEqual(full))
                throw new InvalidOperationException($"Preview disagrees with commit at sample {samples}.");
            ++samples;
        }
        Console.WriteLine($"入力時と確定時の受否・診断が {samples} 組で一致。");
        stores.CheckSequence();
        var store = new PlanStore();
        var edit = new Request(1,[new(1,1,"workers","3"), new(1,2,"workers","2")]);
        Assert(store.Submit(edit,false).Ok && store.Read().Version == 1);
        Assert(!store.Submit(new(1,[new(1,1,"workers","3")]),true).Ok && store.Read().Version == 1);
        Assert(!store.Submit(new(1,[new(1,0,"limit","7"),new(1,0,"limit","8")]),true).Ok);
        Assert(!store.Submit(new(1,[new(1,1,"other","4")]),true).Ok);
        Assert(!store.Submit(new(1,[new(1,1,"workers","1"),new(2,3,"end","12")]),true).Ok);
        Assert(store.Read().Rows.Single(r => r.Team == 1 && r.Job == 1).Workers == 2);
        Assert(store.Submit(edit,true).Plan!.Version == 2);
        Assert(store.Submit(edit,true).Conflict && store.Read().Version == 2);
        Console.WriteLine($"階層・入力・共有・版の検査 {n} 件すべて成功。");
    }
}
