namespace Demo;

// Reuse the stores across requests to catch a stale index, aggregate or draft.
internal sealed class StoreChecks(Plan initial)
{
    private readonly PlanStore scan = new(useIndex: false, initial: initial);
    private readonly (string Name, PlanStore Store)[] alternatives =
    [
        ("index", new PlanStore(useIndex: true, initial: initial)),
        ("delta", new PlanStore(useIndex: true, initial: initial, validation: ValidationMode.Delta)),
        ("hand", new PlanStore(useIndex: true, initial: initial, validation: ValidationMode.Hand))
    ];
    private int requests;

    private static bool Same(GridView? a, GridView? b) =>
        a is null || b is null ? a is null && b is null :
        a.Version == b.Version && a.Close == b.Close && a.Rows.SequenceEqual(b.Rows);

    private void Require(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException($"Planning request {requests} failed: {check}.");
    }

    public Response Submit(Request request, bool commit)
    {
        ++requests;
        var before = scan.Read();
        var expected = scan.Submit(request, commit);
        var after = scan.Read();
        foreach (var (name, store) in alternatives)
        {
            var actual = store.Submit(request, commit);
            Require(actual.Ok == expected.Ok && actual.Conflict == expected.Conflict &&
                actual.Errors.SequenceEqual(expected.Errors), $"{name} acceptance and ordered diagnostics");
            Require(Same(actual.Plan, expected.Plan) && Same(after, store.Read()), $"{name} response and stored values");
        }
        if (commit && expected.Ok)
            Require(Same(after, expected.Plan), "commit returns the published view");
        else
            Require(expected.Plan is null && Same(before, after), "preview or failure changed the plan");
        return expected;
    }

    public void CheckSequence()
    {
        // Each submission is a complete draft. A different cell replaces the earlier request.
        Response Preview(params Change[] edits) => Submit(new Request(1, edits), commit: false);
        Require(Preview(new Change(1, 1, "workers", "3")).Errors.Count == 4, "team capacity");
        Require(Preview(new Change(1, 1, "workers", "-")).Errors is
            [{ Team: 1, Job: 1, Field: "workers" }], "partial input must suppress the old total");
        Require(Preview(new Change(1, 1, "workers", "1")).Ok, "corrected input");
        Require(Preview(new Change(1, 2, "workers", "4")).Errors.Count == 4, "previous correction discarded");
        Require(Preview(new Change(2, 1, "workers", "2")).Ok, "another team with the same job ID");

        var missing = Submit(new(1, [new(1, 1, "workers", "1"), new(2, 9, "workers", "1")]), true);
        Require(!missing.Ok && missing.Errors is [{ Team: 2, Job: 9, Field: "plan" }], "missing job");
        Require(!Submit(new(1, [new(9, 1, "workers", "1")]), true).Ok, "missing team");

        var late = Submit(new(1, [new(2, 3, "start", "-"), new(2, 3, "end", "45")]), true);
        Require(!late.Ok && late.Errors.Select(e => e.Field).Order().SequenceEqual(["close", "end", "start"]),
            "known end and unknown start");
        var corrected = new Request(1, [new(1, 1, "workers", "3"), new(1, 2, "workers", "2"),
            new(2, 1, "workers", "2"), new(2, 3, "end", "45"), new(0, 0, "close", "45")]);
        Require(Submit(corrected, false).Ok && Submit(corrected, true).Ok, "multi-team correction");
        var saved = scan.Read();
        Require(saved is { Version: 2, Close: 45 } &&
            saved.Rows.Single(r => r.Team == 1 && r.Job == 1).Workers == 3 &&
            saved.Rows.Single(r => r.Team == 2 && r.Job == 1).Workers == 2 &&
            saved.Rows.Single(r => r.Team == 2 && r.Job == 3).End == 45, "composite keys and new version");
        Require(Submit(corrected, false).Conflict && Submit(corrected, true).Conflict, "stale version");

        // Start 42 is valid only against the newly committed End 45, never the old End 40.
        var next = new Request(2, [new(2, 3, "start", "42")]);
        Require(Submit(next, false).Ok && Submit(next, true).Ok, "new source after commit");
        var final = scan.Read();
        Require(final.Version == 3 && final.Rows.Single(r => r.Team == 2 && r.Job == 3) is
            { Start: 42, End: 45 }, "changed and preserved values");
        Console.WriteLine($"4 方式の受否、違反順、応答と確定状態が {requests} 回の要求で一致。");
        new StoreChecks(Plan.ForComparison(96)).CheckMixedDrafts();
    }

    private void CheckMixedDrafts()
    {
        long version = 1;
        void Draft(bool valid, Change[] changes)
        {
            var forward = Submit(new(version, changes), false);
            // Input errors can depend on arrival order. Compare each order against the scan.
            var reversed = new Request(version, changes.Reverse().ToArray());
            var preview = Submit(reversed, false);
            var result = Submit(reversed, true);
            Require(forward.Ok == valid && preview.Ok == valid && result.Ok == valid &&
                !forward.Conflict && !preview.Conflict && !result.Conflict, "mixed draft acceptance");
            Require(preview.Errors.SequenceEqual(result.Errors), "preview and commit diagnostic order");
            if (valid) ++version;
            Require(scan.Read().Version == version, "only successful corrections advance the version");
        }

        for (int i = 1; i <= 8; ++i)
        {
            int team = 1 + i % 2, other = 3 - team, job = i * 12;
            string end = (40 + i).ToString();
            // Each team has 95 other workers. Both corrections reach the exact limit.
            Change[] staff = [new(other, 1, "workers", "2"), new(team, 1, "workers", "3"),
                new(team, 0, "limit", "98"), new(other, 0, "limit", "97")];
            Change[] window = [new(team, job, "start", "40"), new(team, job, "end", end),
                new(0, 0, "close", end)];
            Draft(false, [..window, new(team, 1, "workers", "4"), new(other, 1, "workers", "3"),
                new(team, 0, "limit", "98"), new(other, 0, "limit", "97")]);
            Draft(false, [..staff, new(team, job, "start", "-"), new(team, job, "end", end),
                new(other, job, "workers", "2147483648"), new(other, 97, "workers", "1")]);
            Draft(false, [..staff, new(0, 0, "close", "9"), new(team, job, "start", "12"),
                new(team, job, "end", "11"), new(other, job, "end", "-")]);
            Draft(true, [..staff, ..window]);
        }
        Console.WriteLine($"192 行の混合入力で 4 方式が {requests} 回の要求で一致。確定版 {version}。");
    }
}
