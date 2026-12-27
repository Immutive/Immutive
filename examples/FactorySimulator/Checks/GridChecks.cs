namespace FactorySimulator;

internal static class GridChecks
{
    private static int count;
    private static void Require(bool condition, string message)
    {
        count++;
        if (!condition) throw new InvalidOperationException("Grid: " + message);
    }

    public static void Run()
    {
        count = 0;
        CopyOrderAndInput();
        AtomicMachines();
        AtomicRates();
        Refusals();
        SelectionAndRevision();
        Sequences();
        Console.WriteLine($"PASS {count} grid TSV, selection, atomic validation and history checks");
    }

    private static void CopyOrderAndInput()
    {
        var e = new Editor(Factory.Sample());
        var initial = Capture(e);
        Require(e.Copy([2, 1], true) == "100\t5\n100\t10", "Machine copy follows selected display order");
        Require(e.Copy([2, 1], false) == "A\t110\nA\t100", "Rate copy follows row IDs, not equipment or positions");
        Unchanged(e, initial, "Copy is read only");
        foreach (int[] ids in new int[][] { [], [1, 1], [0], [-1], [Factory.MaxId + 1], [999], [1, 2, 3] })
        {
            Require(e.Copy(ids, true) == "" && e.Copy(ids, false) == "", "Invalid copy selections are rejected");
            Unchanged(e, initial, "Rejected copy cannot change state");
        }
        e.Set(new("Rates", 1, "Speed"), "120.0000");
        e.Set(new("Rates", 2, "Speed"), "-");
        var held = Capture(e);
        Require(e.Held && e.Copy([2, 1], false) == "A\t'-\nA\t120.0000", "Copy protects unconverted text and retains numeric spelling");
        Unchanged(e, held, "Copy cannot replace held input with its old numeric value");
        var signed = new Editor(Factory.Sample());
        signed.Set(new("Machines",1,"Uptime"), "+80.00");
        string numbers = signed.Copy([1],true);
        long revision = signed.Revision;
        Require(numbers == "'+80.00\t10" && signed.Paste([1], true, numbers, revision) && signed.Revision == revision,
            "Pasting a protected plus sign back into a decimal is a no-op");
        Require(signed.Paste([1], true, numbers.Replace("10","9"), revision) &&
            signed.Read(new("Machines",1,"Uptime")) == "+80.00" && signed.Working.Machines[0].Power == 9,
            "Editing the second column does not lose the signed numeric spelling");
        Reject(signed,[1],true,"'+1+1\t8","Do not interpret expressions in protected numeric input");
        Reject(signed,[1],true,"''+80\t8","Remove a single escape, never one per layer");
        foreach (string code in new[] { "A\tB", "A\nB", "A\rB" })
        {
            e.Set(new("Rates", 1, "Product"), code);
            var before = Capture(e);
            Require(e.Copy([1], false) == "", "Copy rejects an ambiguous two-column TSV");
            Unchanged(e, before, "Unsafe TSV copy preserves the draft");
        }
        e.Cancel();
        foreach (string code in new[] { "=1+1", "+A", "@ITEM", "＝B", "'2026", "A\"B" })
        {
            e.Rename(1, code);
            Require(!e.Held, "A product code is text, even if a spreadsheet would evaluate it");
            string source = e.Copy([1], false);
            Require(source == (code.Contains('"') ? "\"A\"\"B\"" : "'" + code) + "\t100", "Encode product codes as literal TSV");
            Require(e.Paste([1], false, source.Replace("100","120.0000"), e.Revision) &&
                e.Read(new("Rates",1,"Product")) == code && e.Read(new("Rates",1,"Speed")) == "120.0000",
                "Quoted codes and typed spelling survive a round trip");
            e.Cancel();
        }
    }

    private static void AtomicMachines()
    {
        var e = new Editor(Factory.Sample());
        var committed = e.Committed;
        var baseline = e.Baseline;
        Require(e.Paste([2, 1], true, "50\t7\r\n80\t12\r\n", e.Revision), "Two machine rows accept CRLF and one final newline");
        Require(e.Revision == 1 && !e.Held && e.Dirty && e.Working.Machines[0] is { Id: 1, Uptime: 80m, Power: 12m }
            && e.Working.Machines[1] is { Id: 2, Uptime: 50m, Power: 7m }, "All four values land on the selected IDs without reordering");
        Require(e.Preview.Output == 26400m && e.Preview.Energy == 104.8m && e.Preview.UnitCost == 3144m / 26400m,
            "Independent capacities 80 and 55, power 9.6 plus 3.5 over eight hours");
        Require(ReferenceEquals(e.Committed, committed) && ReferenceEquals(e.Baseline, baseline), "Paste does not apply or reset the comparison basis");
        Require(e.Undo() && !e.CanUndo && e.CanRedo && e.Copy([2, 1], true) == "100\t5\n100\t10" && !e.Dirty,
            "One undo restores all four machine cells");
        Require(e.Redo() && e.Copy([2, 1], true) == "50\t7\n80\t12" && e.Preview.Output == 26400m,
            "One redo restores the complete paste");

        var bounds = new Editor(Factory.Sample());
        Require(bounds.Paste([1, 2], true, "0\t0\n100\t1000000", bounds.Revision)
            && bounds.Preview is { Output: 0m, Energy: 8000000m, UnitCost: null }, "Inclusive machine bounds preserve stopped-output semantics");
    }

    private static void AtomicRates()
    {
        var e = new Editor(Factory.Sample());
        e.Set(new("Machines", 1, "Name"), "Same");
        e.Set(new("Machines", 2, "Name"), "Same");
        long revision = e.Revision;
        Require(e.Paste([2, 1], false, "A\t125\nA\t120", revision) && e.Revision == revision + 1,
            "Same display names cannot redirect the selected rate rows");
        Require(e.Working.Rates[0].Speed == 120m && e.Working.Rates[1].Speed == 125m && e.Preview.Output == 57600m,
            "Rate paste has independently expected bottleneck and output");
        Require(e.Undo() && e.Working.Rates[0].Speed == 100m && e.Working.Rates[1].Speed == 110m
            && e.Working.Machines.All(m => m.Name == "Same"), "Undo preserves unrelated pending edits");
        Require(e.Redo() && e.Working.Rates[0].Speed == 120m && e.Working.Rates[1].Speed == 125m, "Rate redo is atomic");

        var source = Factory.Sample();
        var pair = source with { Products = source.Products.Add(new(2, "B", "Other")), Rates = source.Rates.Add(new(3, 1, "B", 80m)) };
        var swapped = new Editor(pair);
        Reject(swapped, [1], false, "B\t120", "Duplicate product keys must be rejected by full model validation");
        Require(swapped.Paste([1, 3], false, "B\t120\nA\t80", swapped.Revision), "Swapping product keys validates the final batch");
        Require(swapped.Working.Rates.Single(r => r.Id == 1).Product == "B"
            && swapped.Working.Rates.Single(r => r.Id == 3).Product == "A" && swapped.Preview.Output == 38400m,
            "The selected product's rate, not the first row, controls capacity");
        Require(swapped.Undo() && swapped.Copy([1, 3], false) == "A\t100\nB\t80", "Undo never leaves half of a key exchange");
        var missing = new Editor(source with { Products = source.Products.Add(new(2, "B", "Other")) });
        Reject(missing, [1], false, "B\t120", "A registered product still cannot remove the line's required rate");
        var bounds = new Editor(source);
        Require(bounds.Paste([1, 2], false, "A\t0.0001\nA\t1000000", bounds.Revision)
            && bounds.Preview.Output == 0.048m && bounds.Preview.UnitCost == 75000m, "Positive speed boundary uses unrounded arithmetic");
    }

    private static void Refusals()
    {
        var e = new Editor(Factory.Sample());
        foreach (string text in new[] {
            "80\t12\n101\t7", "80\t12\n-0.0001\t7", "80\t12\n50\t1000000.0001", "80\t12\n50\t-1",
            "80\t12\n50\t0.00001", "80\t12\n50\tbad", "80\t12\n50\t1e3", "80\t12\n50\t1,000",
            "80\t12\n50\t79228162514264337593543950336", "80\t12", "80\t12\n50\t7\n90\t9",
            "80\t12\n50", "80\t12\n50\t7\t8", "80\t12\n\n50\t7", "80\t12\n50\t7\n\n", "" })
            Reject(e, [1, 2], true, text, "A later invalid value or wrong rectangle cannot publish a valid prefix");
        foreach (string text in new[] { "A\t120\nA\t0", "A\t120\nA\t-1", "A\t120\nA\t1000000.0001",
            "A\t120\nA\t0.00001", "A\t120\nB\t125", "A\t120\n\t125", "A\t120\n A\t125" })
            Reject(e, [1, 2], false, text, "Every pasted rate must satisfy value and reference constraints");
        foreach (int[] ids in new int[][] { [], [1, 1], [0], [-1], [Factory.MaxId + 1], [999], [1, 999] })
        {
            Reject(e, ids, true, "50\t7\n80\t12", "Machine selection must identify distinct current rows");
            Reject(e, ids, false, "A\t125\nA\t120", "Rate selection must identify distinct current rows");
        }
        e.Set(new("Rates", 2, "Speed"), "-");
        Reject(e, [1], true, "80\t12", "Unconverted input anywhere holds the entire paste");
        e.Set(new("Rates", 2, "Speed"), "0");
        Reject(e, [1], true, "80\t12", "Converted but invalid input also holds the paste");
        var conflicts = new Editor(Factory.Sample());
        conflicts.Rename(1, "B");
        Require(!conflicts.Apply(new("Products", 1, "Code")) && conflicts.Conflicts.Count != 0, "Prepare a valid draft with a refused partial commit");
        Reject(conflicts, [1], true, "101\t7", "A rejected paste cannot clear existing conflict diagnostics");
    }

    private static void SelectionAndRevision()
    {
        var e = new Editor(Factory.Sample());
        long old = e.Revision;
        e.Set(new("Machines", 1, "Power"), "12");
        Reject(e, [1], true, "80\t7", "A delayed clipboard read cannot overwrite a newer edit", old);
        Require(e.Undo() && e.CanRedo, "Prepare a redo branch");
        Reject(e, [1], true, "80\t7", "Undo to equal values cannot revive an old revision", old);
        Reject(e, [1], true, "101\t7", "Rejected validation preserves redo");
        var before = Capture(e);
        Require(e.Paste([1], true, e.Copy([1], true), e.Revision), "Pasting unchanged visible values succeeds");
        Unchanged(e, before, "A no-op paste does not create history or clear redo");
        Require(e.Redo() && e.Read(new("Machines", 1, "Power")) == "12", "Redo remains available after refused and no-op pastes");

        var rows = new Editor(Factory.Sample());
        int removed = rows.Add("Machines", 1);
        Require(rows.Apply(), "Prepare a removable parallel machine");
        rows.Remove("Machines", removed);
        Require(!rows.Held, "Removing the extra machine leaves a valid factory");
        Reject(rows, [removed], true, "80\t7", "A deleted selection cannot be retargeted");
        int replacement = rows.Add("Machines", 1);
        Require(replacement != removed, "Replacement machine has a new identity");
        Reject(rows, [removed], true, "80\t7", "Re-adding a row cannot revive the old selection");

        var source = Factory.Sample();
        var high = new Editor(source with {
            Machines = source.Machines.SetItem(0, source.Machines[0] with { Id = Factory.MaxId }),
            Rates = source.Rates.SetItem(0, source.Rates[0] with { MachineId = Factory.MaxId }) });
        Require(high.Paste([Factory.MaxId], true, "50\t1", high.Revision)
            && high.Preview.Output == 24000m && high.Preview.Energy == 44m, "A valid maximum ID is a key, not an array index");
    }

    private static void Sequences()
    {
        var e = new Editor(Factory.Sample());
        var random = new Random(175);
        for (int step = 0; step < 12; step++)
        {
            var previous = e.Copy([2, 1], true);
            int u1 = random.Next(0, 101), u2 = random.Next(0, 101), p1 = random.Next(0, 101), p2 = random.Next(0, 101);
            string text = $"{u2}\t{p2}\n{u1}\t{p1}";
            if (text == previous)
            {
                p1 = (p1 + 1) % 101;
                text = $"{u2}\t{p2}\n{u1}\t{p1}";
            }
            decimal output = Math.Min(u1, 110m * u2 / 100m) * 480m;
            decimal energy = (p1 * u1 / 100m + p2 * u2 / 100m) * 8m;
            Require(e.Paste([2, 1], true, text, e.Revision) && e.Preview.Output == output && e.Preview.Energy == energy,
                $"Seed 175 step {step}: independent full calculation after ordered paste");
            Require(e.Undo() && e.Copy([2, 1], true) == previous, $"Seed 175 step {step}: one undo restores all cells");
            Require(e.Redo() && e.Copy([2, 1], true) == text && e.Preview.Output == output,
                $"Seed 175 step {step}: one redo restores all cells");
        }
    }

    private sealed record Checkpoint(Draft Working, Draft Committed, Draft Baseline, Draft Valid, Result Preview,
        bool Held, bool Dirty, long Revision, bool CanUndo, bool CanRedo,
        IReadOnlyList<Problem> Problems, IReadOnlyList<Problem> Conflicts, string[] Inputs);

    private static IEnumerable<Cell> Cells(Draft d)
    {
        yield return new("", 0, "Price");
        foreach (var r in d.Lines) foreach (string f in new[] { "Name", "Product" }) yield return new("Lines", r.Id, f);
        foreach (var r in d.Steps) yield return new("Steps", r.Id, "Name");
        foreach (var r in d.Machines) foreach (string f in new[] { "Name", "Uptime", "Power" }) yield return new("Machines", r.Id, f);
        foreach (var r in d.Rates) foreach (string f in new[] { "Product", "Speed" }) yield return new("Rates", r.Id, f);
        foreach (var r in d.Products) foreach (string f in new[] { "Code", "Name" }) yield return new("Products", r.Id, f);
        foreach (var r in d.Shifts) foreach (string f in new[] { "Start", "End" }) yield return new("Shifts", r.Id, f);
        foreach (var r in d.Breaks) foreach (string f in new[] { "Start", "End" }) yield return new("Breaks", r.Id, f);
    }

    private static Checkpoint Capture(Editor e) => new(e.Working, e.Committed, e.Baseline, e.Valid, e.Preview,
        e.Held, e.Dirty, e.Revision, e.CanUndo, e.CanRedo, e.Problems, e.Conflicts, [.. Cells(e.Working).Select(e.Read)]);

    private static void Unchanged(Editor e, Checkpoint before, string reason) => Require(
        ReferenceEquals(e.Working, before.Working) && ReferenceEquals(e.Committed, before.Committed)
        && ReferenceEquals(e.Baseline, before.Baseline) && ReferenceEquals(e.Valid, before.Valid)
        && ReferenceEquals(e.Preview, before.Preview) && ReferenceEquals(e.Problems, before.Problems)
        && ReferenceEquals(e.Conflicts, before.Conflicts) && e.Held == before.Held && e.Dirty == before.Dirty
        && e.Revision == before.Revision && e.CanUndo == before.CanUndo && e.CanRedo == before.CanRedo
        && Cells(e.Working).Select(e.Read).SequenceEqual(before.Inputs), reason);

    private static void Reject(Editor e, IReadOnlyList<int> ids, bool machines, string text, string reason, long? revision = null)
    {
        var before = Capture(e);
        Require(!e.Paste(ids, machines, text, revision ?? e.Revision), reason);
        Unchanged(e, before, reason + ": all state remains unchanged");
    }
}
