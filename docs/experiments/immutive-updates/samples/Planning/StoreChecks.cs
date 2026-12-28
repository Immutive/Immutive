namespace Demo;

// Keep both stores alive across requests so an old index or a previous draft can leak into the next edit.
internal sealed class StoreChecks(Plan initial)
{
    private readonly PlanStore scan = new(useIndex: false, initial: initial);
    private readonly PlanStore indexed = new(useIndex: true, initial: initial);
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
        var before = indexed.Read();
        var expected = scan.Submit(request, commit);
        var actual = indexed.Submit(request, commit);
        var after = indexed.Read();
        Require(actual.Ok == expected.Ok && actual.Conflict == expected.Conflict &&
            actual.Errors.SequenceEqual(expected.Errors), "acceptance and cell diagnostics");
        Require(Same(actual.Plan, expected.Plan) && Same(after, scan.Read()), "response and stored values");
        if (commit && actual.Ok)
            Require(Same(after, actual.Plan), "commit returns the published view");
        else
            Require(actual.Plan is null && Same(before, after), "preview or failure changed the plan");
        return actual;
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
        var saved = indexed.Read();
        Require(saved is { Version: 2, Close: 45 } &&
            saved.Rows.Single(r => r.Team == 1 && r.Job == 1).Workers == 3 &&
            saved.Rows.Single(r => r.Team == 2 && r.Job == 1).Workers == 2 &&
            saved.Rows.Single(r => r.Team == 2 && r.Job == 3).End == 45, "composite keys and new version");
        Require(Submit(corrected, false).Conflict && Submit(corrected, true).Conflict, "stale version");

        // Start 42 is valid only against the newly committed End 45, never the old End 40.
        var next = new Request(2, [new(2, 3, "start", "42")]);
        Require(Submit(next, false).Ok && Submit(next, true).Ok, "new source after commit");
        var final = indexed.Read();
        Require(final.Version == 3 && final.Rows.Single(r => r.Team == 2 && r.Job == 3) is
            { Start: 42, End: 45 }, "changed and preserved values");
        Console.WriteLine($"索引あり・なしの受否、違反、応答と確定状態が {requests} 回の要求で一致。");
    }
}
