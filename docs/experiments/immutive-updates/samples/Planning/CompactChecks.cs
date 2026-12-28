namespace Demo;

internal static class CompactChecks
{
    private static bool Same(GridView? a, GridView? b) =>
        a is null || b is null ? a is null && b is null :
        a.Version == b.Version && a.Close == b.Close && a.Rows.SequenceEqual(b.Rows);

    public static void Run()
    {
        var plan = Plan.ForParentComparison(65);
        var scan = new PlanStore(initial: plan, validation: ValidationMode.Scan);
        var compact = new PlanStore(useIndex: true, initial: plan, validation: ValidationMode.Compact);
        int requests = 0;
        long version = 1;
        GridView? saved = null;

        void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException($"Compact request {requests} failed: {reason}.");
        }

        Response Submit(Request input, bool commit)
        {
            ++requests;
            var reference = scan.Submit(input, commit);
            var actual = compact.Submit(input, commit);
            Require(actual.Ok == reference.Ok && actual.Conflict == reference.Conflict &&
                actual.Errors.SequenceEqual(reference.Errors), "acceptance and ordered cell diagnostics");
            Require(Same(actual.Plan, reference.Plan), "published rows");
            if (commit && actual.Ok)
            {
                if (input.Changes.Length != 0) ++version;
                saved = actual.Plan;
                Require(saved?.Version == version, "published version");
            }
            else Require(actual.Plan is null, "unexpected publication");
            return actual;
        }

        // Project all 6,240 stored rows at checkpoints only. Every commit already returns its view.
        void CheckStored() => Require(saved != null && Same(saved, scan.Read()) &&
            Same(saved, compact.Read()), "stored plan after cancellation, rejection or commit");

        Response Draft(bool valid, Change[] edits, bool commit = false)
        {
            var forward = Submit(new(version, edits), false);
            var reverse = new Request(version, edits.Reverse().ToArray());
            var preview = Submit(reverse, false);
            Require(!forward.Conflict && !preview.Conflict && forward.Ok == valid && preview.Ok == valid,
                "forward and reverse previews");
            if (!commit) return preview;
            var result = Submit(reverse, true);
            Require(!result.Conflict && result.Ok == valid && result.Errors.SequenceEqual(preview.Errors),
                "preview and commit");
            return result;
        }

        static Change Close(string text) => new(0, 0, "close", text);
        static Change End(int team, int job, string text) => new(team, job, "end", text);
        static (int, int)[] Late(Response r) => r.Errors.Where(e => e.Field == "end")
            .Select(e => (e.Team, e.Job)).ToArray();

        Draft(true, [], commit: true);
        // Before shortening, only the edited team's total is cached. The next
        // preview must ignore a cancelled value; a commit must invalidate it.
        Draft(true, [new(63, 32, "workers", "4")]);
        Draft(true, [new(63, 0, "limit", "96")]);
        Draft(true, [new(63, 32, "workers", "4")], commit: true);
        Draft(false, [new(63, 0, "limit", "98")]);
        Draft(true, [new(63, 32, "workers", "3"), new(63, 0, "limit", "98"), Close("50")]);
        Draft(true, [Close("50")]);
        Draft(false, [new(64, 0, "limit", "95")]);
        Draft(true, [new(64, 0, "limit", "96"), new(65, 0, "limit", "96")]);
        var ties = Enumerable.Range(1, 65).SelectMany(t => new[] { (t, 3), (t, 65), (t, 96) });
        Require(Late(Draft(false, [Close("29")])).SequenceEqual(ties), "all tied maxima in source order");
        var over = Draft(false, [new(33, 0, "limit", "97"), End(33, 32, "51"), new(32, 32, "workers", "4"),
            new(33, 33, "workers", "3"), Close("50"), new(32, 0, "limit", "98"), End(32, 33, "52")], true);
        Require(over.Errors.Where(e => e.Field == "limit").Select(e => e.Team).SequenceEqual([32, 33]) &&
            Late(over) is [(32, 33), (33, 32)], "adjacent pages with both rules failing");

        Change[] first = [End(65, 96, "50"), End(1, 96, "30"), new(32, 0, "limit", "98"),
            End(1, 65, "30"), Close("50"), new(32, 32, "workers", "3"), End(32, 32, "50"), End(1, 3, "30")];
        Draft(true, first); // Cancel the complete draft by sending no changes.
        Draft(true, []);
        CheckStored();
        var stale = new Request(version, first);
        Draft(true, first, commit: true);
        Require(Submit(stale, false).Conflict && Submit(stale, true).Conflict, "stale version");
        Require(Late(Draft(false, [Close("49")])) is [(32, 32), (65, 96)], "first committed maxima");
        Draft(true, [End(32, 32, "10"), End(65, 65, "50"), End(32, 33, "50"), End(65, 96, "30")], true);
        Require(Late(Draft(false, [Close("49")])) is [(32, 33), (65, 65)], "same maxima, new targets");
        Draft(false, [End(32, 33, "-"), new(65, 65, "start", "-"), End(65, 65, "58"), Close("49"),
            new(32, 32, "workers", "-"), new(32, 0, "limit", "97")], true);
        Draft(false, [End(65, 97, "20"), new(33, 33, "workers", "100"), End(64, 64, "61")], true);
        CheckStored();

        var many = Enumerable.Range(1, 65).SelectMany(t => new[] { End(t, 32, "55"), End(t, 33, "55") }).ToArray();
        foreach (int count in new[] { 128, 129, 130 })
            Require(Late(Draft(false, many[..count])).SequenceEqual(many.Take(count).Select(c => (c.Team, c.Job))),
                "bulk edit targets across the sparse threshold");
        Draft(true, [..many, Close("55")], true);
        Require(Late(Draft(false, [Close("54")])).Length == many.Length, "committed bulk edits");
        CheckStored();
        Console.WriteLine($"65 班 × 96 行で Compact と Scan の受否・違反順・確定結果が {requests} 件で一致。確定版 {version}。");
        CheckRanges();
        CheckLastMask();
    }

    private static void CheckLastMask()
    {
        var plan = Plan.ForParentComparison(1, spread: true);
        var totals = new PlanTotals(plan, ValidationMode.Compact);
        static Change End(int job, int value) => new(1, job, "end", value.ToString());

        void Check(int close, int rechecked, int[] late, params Change[] edits)
        {
            var draft = GridDraft.Read([new(0, 0, "close", close.ToString()), ..edits]);
            var scan = new List<Problem>();
            PlanRules.Validate(plan, draft, scan, full: true);
            var actual = new List<Problem>();
            if (!totals.TryValidate(plan, draft, actual) || !actual.SequenceEqual(scan) ||
                !actual.Where(p => p.Field == "end").Select(p => p.Job).SequenceEqual(late))
                throw new InvalidOperationException($"Compact cached mask disagreed at closing {close}.");
            if (totals.RecheckedRows != rechecked)
                throw new InvalidOperationException(
                    $"Closing {close}: rechecked {totals.RecheckedRows} rows, expected {rechecked}.");
        }

        // Ends are 30, 29, 28, then 10. Only the first page needs a scan.
        Check(25, 32, [1, 2, 3]);
        for (int close = 10; close < 28; ++close) Check(close, 0, [1, 2, 3]);
        Check(25, 0, [], End(3, 25), End(2, 25), End(1, 25));
        Check(25, 0, [1, 2, 3]); // Cancelling a repair restores all original targets.

        // Cross the upper boundary with an overlay. Cache the source, not the edits.
        Check(28, 32, [2, 32], End(32, 29), End(1, 28));
        Check(28, 0, [1, 2]);
        Check(27, 32, [1, 2, 3]); // Only the most recent interval is retained.
        Check(9, 32, [..Enumerable.Range(1, 96)]);
        Check(9, 0, [..Enumerable.Range(1, 96)]);
        Check(10, 32, [1, 2, 3]);

        // The same max, runner-up and ties now describe a different set below 28.
        var swap = GridDraft.Read([End(32, 28), End(3, 10)]);
        plan = plan.TryCommit(swap, out _, totals) ?? throw new InvalidOperationException("Swap rejected.");
        totals = totals.ForNextVersion(plan) ?? throw new InvalidOperationException("No next compact view.");
        Check(25, 32, [1, 2, 32]);
        Check(27, 0, [1, 2, 32]);
        Console.WriteLine("Compact mask reuse matched Scan across interval boundaries, repairs and a commit.");
    }

    private static void CheckRanges()
    {
        // Heterogeneous end times exercise both the exact mask and rechecking
        // below the second highest value in a page. Include a partial last block.
        var original = Plan.ForParentComparison(35);
        var input = new List<Change>();
        for (int t = 1; t <= 35; t++)
        for (int j = 1; j <= 96; j++)
            input.Add(new(t, j, "end", (1 + j * 13 % (1 + t * 19 % 60)).ToString()));
        var plan = original.TryCommit(GridDraft.Read([..input]), out _) ?? throw new InvalidOperationException();
        var totals = new PlanTotals(plan, ValidationMode.Compact);
        for (int close = 60; close >= 1; close--)
        {
            var draft = GridDraft.Read([new(0, 0, "close", close.ToString()),
                new(35, 32, "end", "60"), new(1, 96, "end", "1"),
                new(33, 0, "limit", "96"), new(33, 65, "workers", "2")]);
            var expected = new List<Problem>();
            PlanRules.Validate(plan, draft, expected, full: true);
            var actual = new List<Problem>();
            if (!totals.TryValidate(plan, draft, actual) || !actual.SequenceEqual(expected) ||
                totals.RangesReady != (close < 60))
                throw new InvalidOperationException($"Compact range check failed at closing {close}.");
        }
        Console.WriteLine("All 60 closing bounds matched full diagnostics without fallback; range index deferred until shortening.");
    }
}
