namespace Demo;

// Reuse the stores across requests to catch a stale index, aggregate or draft.
internal sealed class StoreChecks(Plan initial)
{
    private readonly PlanStore scan = new(useIndex: false, initial: initial);
    private readonly (string Name, PlanStore Store)[] alternatives =
    [
        ("index", new PlanStore(useIndex: true, initial: initial)),
        ("delta", new PlanStore(useIndex: true, initial: initial, validation: ValidationMode.Delta)),
        ("hand", new PlanStore(useIndex: true, initial: initial, validation: ValidationMode.Hand)),
        ("parent", new PlanStore(useIndex: true, initial: initial, validation: ValidationMode.Parent)),
        ("parent-hand", new PlanStore(useIndex: true, initial: initial, validation: ValidationMode.ParentHand)),
        ("tree", new PlanStore(useIndex: true, initial: initial, validation: ValidationMode.DerivedTree)),
        ("derived", new PlanStore(useIndex: true, initial: initial, validation: ValidationMode.Derived)),
        ("compact", new PlanStore(useIndex: true, initial: initial, validation: ValidationMode.Compact))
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
        Console.WriteLine($"{alternatives.Length + 1} 方式の受否、違反順、応答と確定状態が {requests} 回の要求で一致。");
        new StoreChecks(Plan.ForComparison(96)).CheckMixedDrafts();
        new StoreChecks(Plan.ForParentComparison()).CheckClosingDrafts();
    }

    // Each successful draft below changes at least one value. Failed attempts must preserve the version.
    private Response Draft(bool valid, Change[] changes)
    {
        long version = scan.Read().Version;
        var forward = Submit(new(version, changes), false);
        // Input errors can depend on arrival order. Compare each order against the scan.
        var reversed = new Request(version, changes.Reverse().ToArray());
        var preview = Submit(reversed, false);
        var result = Submit(reversed, true);
        Require(forward.Ok == valid && preview.Ok == valid && result.Ok == valid &&
            !forward.Conflict && !preview.Conflict && !result.Conflict, "mixed draft acceptance");
        Require(preview.Errors.SequenceEqual(result.Errors), "preview and commit diagnostic order");
        Require(scan.Read().Version == version + (valid ? 1 : 0), "only successful corrections advance the version");
        return result;
    }

    private void CheckMixedDrafts()
    {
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
        Console.WriteLine($"192 行の混合入力で {alternatives.Length + 1} 方式が {requests} 回の要求で一致。確定版 {scan.Read().Version}。");
    }

    private void CheckClosingDrafts()
    {
        static Change Close(string text) => new(0, 0, "close", text);
        static Change End(int team, int job, string text) => new(team, job, "end", text);
        static (int, int)[] Late(Response result) => result.Errors
            .Where(e => e.Field == "end").Select(e => (e.Team, e.Job)).ToArray();

        Draft(true, [Close("50")]); // Exactly the three co-latest jobs in team 1.
        int[] ties = [3, 65, 96];
        for (int mask = 0; mask < 7; mask++)
        {
            var moved = ties.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
            var result = Draft(false, [Close("30"), ..moved.Select(id => End(1, id, "28"))]);
            Require(Late(result).SequenceEqual(ties.Except(moved).Select(id => (1, id))), "remaining ties");
        }

        Change[] earlier = [End(1, 96, "28"), End(1, 3, "27"), End(1, 65, "26")];
        var otherTeams = Enumerable.Range(2, 7).SelectMany(team => ties.Select(id => (team, id)));
        Require(Late(Draft(false, [..earlier, Close("29")])).SequenceEqual(otherTeams), "other teams' maxima");
        Draft(false, [End(1, 3, "-"), Close("30"), End(1, 65, "31"), new(1, 65, "start", "-"), End(1, 96, "28")]);
        Draft(false, [..earlier, Close("-"), new(8, 3, "workers", "-")]);
        Draft(false, [..earlier, Close("30"), End(1, 97, "31")]);
        var over = Draft(false, [End(8, 65, "31"), new(1, 0, "limit", "95"), ..earlier,
            Close("30"), End(2, 65, "32"), new(2, 3, "workers", "5")]);
        Require(Late(over).SequenceEqual([(2, 65), (8, 65)]) &&
            over.Errors.Count(e => e.Field == "limit") == 2, "time and capacity diagnostics");

        // Lower every tied maximum, then move the latest job between teams across versions.
        Draft(true, [..earlier, Close("30")]);
        Require(Late(Draft(false, [Close("29")])).SequenceEqual(otherTeams), "old maxima removed");
        Change[] extension = [End(8, 96, "48"), Close("48"), End(1, 65, "47")];
        var stale = new Request(scan.Read().Version, extension);
        Draft(true, extension);
        Require(Submit(stale, false).Conflict && Submit(stale, true).Conflict, "stale extension");
        Require(Late(Draft(false, [Close("47")])) is [(8, 96)], "new maximum");
        Draft(true, [Close("47"), End(8, 96, "30")]);
        Require(Late(Draft(false, [Close("46")])) is [(1, 65)], "next maximum");
        Draft(true, [End(1, 65, "26"), Close("30")]);
        // The stack overlay accepts up to 128 targets. Exercise both sides of
        // the boundary, then commit a larger draft and shorten the time again.
        Change[] many = Enumerable.Range(0, 129).Select(i => End(1 + i / 96, 1 + i % 96, "20")).ToArray();
        Draft(false, [..many[..128], Close("19")]);
        Draft(false, [..many, Close("19")]);
        Draft(true, many);
        Draft(false, [Close("19")]);
        Console.WriteLine($"768 行の終業変更で {alternatives.Length + 1} 方式が {requests} 回の要求で一致。確定版 {scan.Read().Version}。");
    }
}
