using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace FactorySimulator;

internal static class Checks
{
    private static int count;

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
        count++;
    }

    public static Task Run()
    {
        count = 0;
        Calculation();
        Validation();
        SafetyBounds();
        RateOrdering();
        Json();
        SharedEdits();
        PendingEdits();
        CommitWhileEditing();
        PartialApplication();
        SubtreeSnapshots();
        DiagnosticTargets();
        BreakTargets();
        ProductRename();
        IdentityAndHistory();
        BoundedHistory();
        HeldBeyondHistoryLimit();
        ImportConflict();
        Sequences();
        Console.WriteLine($"PASS {count} factory calculation, validation, JSON, identity, partial application and history checks");
        return Task.CompletedTask;
    }

    private static void DiagnosticTargets()
    {
        var e = new Editor(Factory.Sample());
        e.Remove("Machines", 1);
        Require(e.Problems.Any(p => p is { Table: "Steps", Id: 1, Field: "" }) &&
            !e.Problems.Any(p => p is { Table: "Steps", Id: 1, Field: "Name" }),
            "The missing machine belongs to its parent step, not its name");
        var product = new Cell("Lines", 1, "Product");
        e.Set(product, "B");
        Require(!e.Apply(product) && e.Conflicts.Any(p => p is { Table: "Machines", Id: 1, Field: "" }) &&
            !e.Problems.Any(p => p is { Table: "Machines", Id: 1 }),
            "Only the partial candidate contains the removed machine");
        e.Set(product, "A");
        Require(e.Conflicts.Count == 0 && e.Problems.Count != 0, "Keep the independent structural error");
        e.Add("Machines", 1);
        Require(!e.Held, "Adding a machine resolves the step problem");
        e.Cancel();
        e.Remove("Rates", 1);
        Require(e.Problems.Any(p => p is { Table: "Machines", Id: 1, Field: "" }) &&
            e.Problems.Any(p => p is { Table: "Lines", Id: 1, Field: "Product" }),
            "Offer both possible repairs for a missing rate");
        e.Add("Rates", 1);
        Require(!e.Held, "Adding a rate resolves both problems");
        int line = e.Add("Lines");
        Require(e.Problems.Any(p => p.Table == "Lines" && p.Id == line && p.Field == ""),
            "A missing step belongs to the new line");
        e.Set(new("Lines", line, "Name"), "");
        Require(e.Problems.Any(p => p.Table == "Lines" && p.Id == line && p.Field == "Name"),
            "Independent name validation still targets the field");
    }

    private static void BreakTargets()
    {
        var initial = Factory.Sample() with { Shifts = [new(7, 480, 1020)] };
        void Expect(int start, int end, params (string Table, int Id, string Field)[] targets)
        {
            var draft = initial with { Breaks = [new(9, 7, start, end)] };
            var actual = Factory.Validate(draft).Select(p => (p.Table, p.Id, p.Field)).ToHashSet();
            Require(actual.SetEquals(targets), $"Wrong repair targets for break {start}–{end}");
        }

        var early = ("Breaks", 9, "Start");
        var late = ("Breaks", 9, "End");
        var open = ("Shifts", 7, "Start");
        var close = ("Shifts", 7, "End");
        Expect(479, 500, early, open);
        Expect(1000, 1021, late, close);
        Expect(479, 1020, early, open);
        Expect(480, 1021, late, close);
        Expect(479, 1021, early, open, late, close);
        Expect(-1, 500, early, open);
        Expect(1000, 1441, late, close);
        Expect(480, 1020);
        Expect(720, 720, late);

        // 1,441 minutes in total violates the range as well as containment and overlap.
        var overlap = Factory.Validate(initial with
        {
            Shifts = [new(7, 1, 1440)],
            Breaks = [new(9, 7, 0, 720), new(10, 7, 719, 1440)]
        });
        Require(overlap.Select(p => (p.Table, p.Id, p.Field)).ToHashSet().SetEquals(
            [early, open, ("Breaks", 9, "End"), ("Breaks", 10, "Start")]),
            "Overlapping breaks must not point to the unrelated shift end");
    }

    private static void Calculation()
    {
        var initial = Factory.Sample();
        Require(Factory.Validate(initial).Count == 0, "The published initial example is valid");
        var original = Factory.Build(initial);
        Require(Same(original.Edit(), initial), "The immutable model preserves every editable row and order");
        var first = Factory.Calculate(initial);
        Require(first is { Minutes: 480, Output: 48000m, Energy: 120m, UnitCost: 0.075m },
            "100 bottles/minute × 480 minutes; (10 + 5) kW × 8 hours; 3600 / 48000");
        Require(first.Steps.Single(s => s.StepId == 1) is { Capacity: 100m, Bottleneck: true } &&
            first.Steps.Single(s => s.StepId == 2) is { Capacity: 110m, Bottleneck: false },
            "The initial bottleneck is filling");

        var faster = Rate(initial, 1, 120m);
        var next = Factory.Calculate(faster);
        Require(next.Output == 52800m && next.Output - first.Output == 4800m &&
            (next.Output - first.Output) / first.Output == 0.1m && next.Energy == 120m && next.UnitCost == 3m / 44m,
            "Filling at 120 changes output by 4800 and 10 percent without changing installed power");
        Require(next.Steps.Single(s => s.StepId == 2).Bottleneck && !next.Steps.Single(s => s.StepId == 1).Bottleneck,
            "Packaging becomes the bottleneck");
        Require(original.Edit().Rates.Single(r => r.Id == 1).Speed == 100m,
            "Recalculation cannot mutate the accepted snapshot");
        var tie = Factory.Calculate(Rate(initial, 1, 110m));
        Require(tie.Output == 52800m && tie.Steps.Count(s => s.Bottleneck) == 2,
            "Both equally limiting steps are reported");

        var parallel = Rate(initial, 1, 60m) with
        {
            Machines = initial.Machines.Add(new(3, 1, initial.Machines[0].Name, 50m, 4m)),
            Rates = Rate(initial, 1, 60m).Rates.Add(new(3, 3, "A", 80m))
        };
        var combined = Factory.Calculate(parallel);
        Require(Factory.Validate(parallel).Count == 0 && combined.Steps.Single(s => s.StepId == 1).Capacity == 100m &&
            combined.Output == 48000m && combined.Energy == 136m && combined.UnitCost == 0.085m,
            "Parallel capacity is 60 + 80 × 0.5; power is (10 + 4 × 0.5 + 5) × 8");

        var twoLines = initial with
        {
            Lines = initial.Lines.Add(new(2, "Second line", "A")),
            Steps = initial.Steps.Add(new(3, 2, "Second filling")),
            Machines = initial.Machines.Add(new(4, 3, "Second filler", 100m, 2m)),
            Rates = initial.Rates.Add(new(4, 4, "A", 30m))
        };
        var total = Factory.Calculate(twoLines);
        Require(Factory.Validate(twoLines).Count == 0 && total.Output == 62400m && total.Energy == 136m &&
            total.UnitCost == 17m / 260m && total.Steps.Where(s => s.Bottleneck).Select(s => s.StepId).Order().SequenceEqual([1, 3]),
            "Independent line outputs add: 48000 + 14400; each line retains its own bottleneck");

        var stopped = initial with { Machines = initial.Machines.SetItem(0, initial.Machines[0] with { Uptime = 0m }) };
        var idle = Factory.Calculate(stopped);
        Require(Factory.Validate(stopped).Count == 0 && idle.Output == 0m && idle.Energy == 40m && idle.UnitCost is null,
            "A stopped filling step gives zero output while the enabled packer still consumes power");
        var allStopped = Factory.Calculate(initial with { Machines = [.. initial.Machines.Select(m => m with { Uptime = 0m })] });
        Require(allStopped.Output == 0m && allStopped.Energy == 0m && allStopped.UnitCost is null,
            "Fully stopped equipment has zero energy and no defined per-unit cost");
        var dayOff = initial with { Breaks = [new(1, 1, 480, 1020)] };
        var noTime = Factory.Calculate(dayOff);
        Require(Factory.Validate(dayOff).Count == 0 && noTime is { Minutes: 0, Output: 0m, Energy: 0m, UnitCost: null },
            "A shift fully covered by a break is valid and produces nothing");
        var fractions = Factory.Calculate(Rate(initial, 1, 99.9999m));
        Require(fractions.Output == 47999.952m, "Calculation retains precision until display formatting");

        var adjacent = initial with { Shifts = initial.Shifts.Add(new(2, 1020, 1080)) };
        Require(Factory.Validate(adjacent).Count == 0 && Factory.Calculate(adjacent) is { Minutes: 540, Output: 54000m, Energy: 135m },
            "Adjacent shifts count every minute once");
        var breaks = initial with { Breaks = [new(1, 1, 720, 750), new(2, 1, 750, 780)] };
        Require(Factory.Validate(breaks).Count == 0 && Factory.Calculate(breaks).Minutes == 480,
            "Adjacent breaks are not overlapping breaks");
        Require(Factory.Calculate(initial with { Price = 0m }).UnitCost == 0m &&
            Factory.Calculate(initial with { Machines = [.. initial.Machines.Select(m => m with { Power = 0m })] }).Energy == 0m,
            "Zero tariff and zero power are valid numeric boundaries");
    }

    private static void Validation()
    {
        var d = Factory.Sample();
        Reject(Rate(d, 1, 0m), "Rates", 1, "Speed", "Zero speed must not be silently treated as stopped equipment");
        Reject(Rate(d, 1, -1m), "Rates", 1, "Speed", "Negative speed");
        Reject(Rate(d, 1, 1000001m), "Rates", 1, "Speed", "Speed upper boundary");
        Reject(Rate(d, 1, 1.00001m), "Rates", 1, "Speed", "More than four fractional digits");
        foreach (decimal uptime in new[] { -0.0001m, 100.0001m })
            Reject(d with { Machines = d.Machines.SetItem(0, d.Machines[0] with { Uptime = uptime }) },
                "Machines", 1, "Uptime", "Uptime remains within 0 and 100 percent");
        Reject(d with { Machines = d.Machines.SetItem(0, d.Machines[0] with { Power = -1m }) },
            "Machines", 1, "Power", "Negative power");

        foreach (var invalid in new[]
        {
            d with { Price = -1m },
            d with { Lines = [] },
            d with { Lines = d.Lines.Add(d.Lines[0]) },
            d with { Steps = d.Steps.RemoveAt(0) },
            d with { Machines = d.Machines.RemoveAt(0) },
            d with { Rates = d.Rates.RemoveAt(0) },
            d with { Rates = d.Rates.Add(d.Rates[0] with { Id = 5 }) },
            d with { Products = d.Products.Add(d.Products[0] with { Id = 5 }) },
            d with { Products = d.Products.SetItem(0, d.Products[0] with { Code = "B" }) },
            d with { Machines = d.Machines.SetItem(0, d.Machines[0] with { StepId = 99 }) },
            d with { Rates = d.Rates.SetItem(0, d.Rates[0] with { MachineId = 99 }) },
            d with { Steps = d.Steps.SetItem(0, d.Steps[0] with { LineId = 99 }) },
            d with { Shifts = d.Shifts.Add(new(2, 1019, 1080)) },
            d with { Breaks = [new(1, 1, 720, 751), new(2, 1, 750, 780)] },
            d with { Breaks = [new(1, 1, 479, 500)] },
            d with { Breaks = [new(1, 1, 1000, 1021)] },
            d with { Breaks = [new(1, 99, 720, 780)] },
            d with { Shifts = [new(1, 1020, 480)] },
            d with { Lines = d.Lines.SetItem(0, d.Lines[0] with { Name = " " }) }
        }) Reject(invalid, null, 0, null, "Invalid shape, reference, interval or name cannot produce an accepted model");

        var ordinal = d with { Products = d.Products.Add(new(2, "a", "Lower-case product")) };
        Require(Factory.Validate(ordinal).Count == 0, "Product codes use ordinal identity rather than translated display names");
        DuplicateDiagnostics();
    }

    private static void DuplicateDiagnostics()
    {
        var draft = Factory.Sample();
        var products = draft with
        {
            Products = [new(1, "A", "One"), new(2, "B", "Two"), new(3, "B", "Three"),
                new(4, "A", "Four"), new(5, "B", "Five"), new(6, "a", "Six")]
        };
        var codes = Factory.Validate(products);
        Require(codes.All(p => p is { Table: "Products", Field: "Code" }) &&
            codes.Select(p => p.Id).SequenceEqual([2, 3, 5, 1, 4]),
            "Report code groups at the first repeat, respecting case and row order");

        var missingCodes = products with
        {
            Products = [.. products.Products, new(7, null!, "Seven"), new(8, null!, "Eight")]
        };
        Require(Factory.Validate(missingCodes).Select(p => p.Id).SequenceEqual([2, 3, 5, 1, 4, 7, 8]),
            "Missing product codes remain separate input errors when other codes repeat");

        var rates = draft with
        {
            Rates = [.. draft.Rates, new(3, 2, "A", 0m), new(4, 1, "A", 10m),
                new(5, 2, "A", 20m), new(6, 1, "missing", 10m), new(7, 1, "missing", 10m)]
        };
        var problems = Factory.Validate(rates);
        Require(problems.All(p => p.Table == "Rates") && problems.Select(p => (p.Id, p.Field)).SequenceEqual(
            [(3, "Speed"), (2, "Product"), (3, "Product"), (5, "Product"), (1, "Product"),
             (4, "Product"), (6, "Product"), (7, "Product")]),
            "Keep earlier speed errors and do not group unregistered products");

        long Measure(int count)
        {
            var repeated = draft with
            {
                Rates = [draft.Rates[1], .. Enumerable.Range(1, count).Select(id => new RateRow(id + 2, 1, "A", 10m))]
            };
            _ = Factory.Validate(repeated);
            long before = GC.GetAllocatedBytesForCurrentThread();
            var result = Factory.Validate(repeated);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Require(result.Count == count && result.Select(p => p.Id).SequenceEqual(Enumerable.Range(3, count)),
                "Report each repeated rate exactly once in input order");
            return allocated;
        }

        long small = Measure(64);
        long large = Measure(256);
        Console.WriteLine($"Repeated rate validation: 64 rows {small} B, 256 rows {large} B");
        // Four times as many rows: allow collection resizing, but catch quadratic diagnostic creation.
        Require(large < 8 * small, "Repeated rate diagnostics must not allocate once per pair");
    }

    private static void SafetyBounds()
    {
        var d = Factory.Sample();
        foreach (var invalid in new[]
        {
            d with { Lines = default },
            d with { Machines = [null!] },
            d with { Products = d.Products.SetItem(0, d.Products[0] with { Code = null! }) },
            d with { Lines = d.Lines.SetItem(0, d.Lines[0] with { Id = 0 }) },
            d with { Products = d.Products.SetItem(0, d.Products[0] with { Id = Factory.MaxId + 1 }) },
            d with { Products = d.Products.SetItem(0, d.Products[0] with { Id = int.MaxValue }) },
            d with { Price = decimal.MaxValue },
            Rate(d, 1, decimal.MaxValue),
            d with { Machines = d.Machines.SetItem(0, d.Machines[0] with { Power = decimal.MaxValue }) },
            d with { Shifts = [new(1, int.MinValue, int.MaxValue)] },
            d with { Breaks = [new(1, 1, int.MinValue, int.MaxValue)] },
            d with { Lines = [.. Enumerable.Range(1, 65).Select(id => new LineRow(id, "Line", "A"))] }
        }) Reject(invalid, null, 0, null, "Out-of-range or malformed data is rejected before calculation");
        Require(Factory.Validate(d with { Products = d.Products.SetItem(0, d.Products[0] with { Id = Factory.MaxId }) }).Count == 0,
            "The maximum documented existing row ID is accepted");

        // All permitted table sizes together. The first 44 breaks last two minutes, the rest one:
        // 32 × 45 − (44 × 2 + 212) = 1140 minutes = 19 hours.
        string Code(int id) => "P" + id.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(23, '0');
        string longName = new('設', 80);
        var largest = new Draft(1_000_000m,
            [.. Enumerable.Range(1, 64).Select(id => new LineRow(id, longName, Code(1)))],
            [.. Enumerable.Range(1, 256).Select(id => new StepRow(id, (id - 1) / 4 + 1, longName))],
            [.. Enumerable.Range(1, 1024).Select(id => new MachineRow(id, (id - 1) / 4 + 1, longName, 100m, 1_000_000m))],
            [.. Enumerable.Range(1, 4096).Select(id => new RateRow(id, (id - 1) / 4 + 1, Code((id - 1) % 4 + 1), 1_000_000m))],
            [.. Enumerable.Range(1, 128).Select(id => new ProductRow(id, Code(id), longName))],
            [.. Enumerable.Range(1, 32).Select(id => new ShiftRow(id, (id - 1) * 45, id * 45))],
            [.. Enumerable.Range(1, 256).Select(id => new BreakRow(id, (id - 1) / 8 + 1,
                (id - 1) / 8 * 45 + (id - 1) % 8 * 4,
                (id - 1) / 8 * 45 + (id - 1) % 8 * 4 + (id <= 44 ? 2 : 1)))]);
        Require(Factory.Validate(largest).Count == 0, "Every table can reach its documented bound at once");
        var result = Factory.Calculate(largest);
        Require(result is { Minutes: 1140, Output: 291840000000m, Energy: 19456000000m } &&
            result.UnitCost == 1_000_000m / 15m && result.Steps.Count == 256 && result.Steps.All(s => s.Bottleneck),
            "Maximum accepted inputs calculate without overflow or loss of tied steps");
        Require(Documents.Import(Documents.Export(largest)) is { } roundTrip && Same(roundTrip, largest),
            "A maximum-size accepted export remains importable");
    }

    private static void RateOrdering()
    {
        // The two products differ only by case. Their rows interleave across machines.
        foreach (int count in new[] { 127, 128, 256 })
        {
            var ids = Enumerable.Range(1, count).ToArray();
            var draft = Factory.Sample() with
            {
                Steps = [new(1, 1, "Mix")],
                Machines = [.. ids.Select(i => new MachineRow(i, 1, "Mixer", 100m, 1m))],
                Products = [new(1, "A", "One"), new(2, "a", "Two")],
                Rates = [.. ids.Reverse().Select(i => new RateRow(count + i, i, "a", 2m)),
                         .. ids.Select(i => new RateRow(i, i, "A", 1m))]
            };
            var other = draft with { Lines = [new(1, "Line 1", "a")] };
            Require(Same(Factory.Build(draft).Edit(), draft) && Factory.Calculate(draft).Output == count * 480m &&
                Factory.Calculate(other).Output == count * 960m, "Preserve rate order and select the exact product");

            var broken = draft with
            {
                Rates = [.. draft.Rates.RemoveAt(count), new(3 * count, 2, "A", 3m),
                         new(3 * count + 1, 0, "Missing", 1m)]
            };
            Require(Factory.Validate(broken).Select(p => (p.Table, p.Id, p.Field)).SequenceEqual(
                [("Machines", 1, ""), ("Lines", 1, "Product"), ("Rates", 2, "Product"),
                 ("Rates", 3 * count, "Product"), ("Rates", 3 * count + 1, "MachineId"),
                 ("Rates", 3 * count + 1, "Product")]),
                "Report missing, duplicate and unrelated invalid rates in the original order");
        }
    }

    private static void Json()
    {
        var sample = Factory.Sample();
        string json = Documents.Export(sample);
        Require(Documents.Import(json) is { } restored && Same(restored, sample) &&
            Factory.Calculate(restored).Output == 48000m, "JSON preserves row identity, order and calculated results");
        foreach (string invalid in new[] { "null", "[]", "{}", "{", json + json })
            Require(Documents.Import(invalid) is null, "Reject malformed or incomplete documents");
        var root = JsonNode.Parse(json)!.AsObject();
        root["unexpected"] = 1;
        Require(Documents.Import(root.ToJsonString()) is null, "Reject unknown top-level JSON fields");
        string firstKey = JsonNode.Parse(json)!.AsObject().First().Key;
        string duplicate = json.Insert(json.IndexOf('{') + 1, $"\"{firstKey}\":null,");
        Require(Documents.Import(duplicate) is null, "Reject duplicate JSON properties");
        var repeated = JsonNode.Parse(json)!.AsObject();
        var rates = repeated["settings"]!["rates"]!.AsArray();
        for (int id = 3; id <= 5; id++)
        {
            var copy = rates[0]!.DeepClone();
            copy["id"] = id;
            rates.Add(copy);
        }
        Require(Documents.Import(repeated.ToJsonString()) is null, "Reject repeated rates even with unique row IDs");
        foreach (string field in new[] { "lines", "steps", "machines", "rates", "products", "shifts", "breaks" })
        {
            var missing = JsonNode.Parse(json)!.AsObject();
            missing["settings"]!.AsObject().Remove(field);
            Require(Documents.Import(missing.ToJsonString()) is null, "Reject missing required array " + field);
        }
        foreach (Action<JsonObject> corrupt in new Action<JsonObject>[]
        {
            root => root["version"] = 2,
            root => root["settings"] = null,
            root => root["settings"]!["rates"] = null,
            root => root["settings"]!["machines"]![0] = null,
            root => root["settings"]!["products"]![0]!["code"] = null,
            root => root["settings"]!["products"]![0]!["id"] = int.MaxValue,
            root => root["settings"]!["rates"]![0]!["speed"] = 0,
            root => root["settings"]!["rates"]![0]!["extra"] = 1
        })
        {
            var invalid = JsonNode.Parse(json)!.AsObject();
            corrupt(invalid);
            Require(Documents.Import(invalid.ToJsonString()) is null, "Reject invalid version, null, reference or nested property");
        }
        string compact = JsonNode.Parse(json)!.ToJsonString();
        string nestedDuplicate = compact.Replace("\"price\":30", "\"price\":30,\"price\":30", StringComparison.Ordinal);
        Require(nestedDuplicate != compact && Documents.Import(nestedDuplicate) is null, "Reject duplicate nested JSON properties");
        string surrogate = json.Replace("Citrus", "\\uD800", StringComparison.Ordinal);
        Require(surrogate != json && Documents.Import(surrogate) is null, "Reject an unpaired surrogate without leaking an input exception");
        string overflow = compact.Replace("\"price\":30", "\"price\":79228162514264337593543950336", StringComparison.Ordinal);
        Require(overflow != compact && Documents.Import(overflow) is null, "Reject a raw number beyond decimal range without leaking an input exception");
        Require(Documents.Import(json.PadRight(Documents.Limit + 1)) is null, "Reject oversized input before parsing");
    }

    private static void SharedEdits()
    {
        var e = new Editor(Factory.Sample());
        var filling = new Cell("Rates", 1, "Speed");
        var packing = new Cell("Rates", 2, "Speed");
        e.Set(filling, "120");
        Require(e.Read(filling) == "120" && e.Working.Rates.Single(r => r.Id == 1).Speed == 120m &&
            e.Committed.Rates.Single(r => r.Id == 1).Speed == 100m && !e.Held && e.Preview.Output == 52800m,
            "One shared edit changes the preview before confirmation");
        e.Set(packing, "0");
        Require(e.Read(packing) == "0" && e.Held && e.Preview.Output == 52800m &&
            e.Problems.Any(p => p.Table == "Rates" && p.Id == 2 && p.Field == "Speed"),
            "An invalid positive-speed input is retained and holds the last normal result");
        e.Set(packing, "?");
        Require(e.Read(packing) == "?" && e.Held && e.Preview.Output == 52800m,
            "Unconverted input cannot replace the previous normal result");
        e.Set(packing, "130");
        Require(!e.Held && e.Preview.Output == 57600m && e.Problems.Count == 0,
            "Correction resumes calculation with both current values");
        Require(e.Undo() && e.Held && e.Read(packing) == "?" && e.Redo() && !e.Held && e.Preview.Output == 57600m,
            "Undo and redo preserve invalid input text and resume from the current draft");
        e.Cancel();
        Require(!e.Held && e.Preview.Output == 48000m && Same(e.Working, e.Committed), "Cancellation restores the accepted configuration");
    }

    private static void PendingEdits()
    {
        var e = new Editor(Factory.Sample());
        var speed = new Cell("Rates", 1, "Speed");
        var power = new Cell("Machines", 2, "Power");
        e.Set(speed, "120");
        e.Set(speed, "100");
        Require(!e.Dirty, "Returning to the applied spelling clears the last mark without applying");
        e.Set(speed, "-");
        e.Set(power, "9");
        Require(e.Held && e.Pending.Count == 2 && e.Pending[speed].Before == "100" &&
            e.Pending[speed].After == "-" && e.Pending[power].After == "9" &&
            e.Touched("Lines",1) && e.Touched("Machines",1), "Pending input is independent of the last valid preview");
        e.RestoreField(speed);
        Require(!e.Held && !e.Touched("Machines",1) && e.Pending.Count == 1 &&
            e.Apply(power) && !e.Dirty && e.Comparison.Changes.Count() == 1, "Field reset and apply keep report baseline");
        Require(e.Undo() && e.Undo() && e.Read(speed) == "-" && e.Pending.Count == 2, "Undo restores pending text");
        e.Cancel();
        e.MoveStep(1,1);
        Require(e.Touched("Steps",1) && e.Touched("Steps",2) && e.Touched("Lines",1), "Mark both surviving steps");
        e.Undo();
        int third = e.Add("Steps",1);
        e.Add("Machines",third);
        Require(e.Apply(), "Prepare a third step");
        e.Remove("Steps",2);
        e.MoveStep(third,-1);
        Require(e.Pending[new("Steps",third,"")] == new PendingChange("Reordered","#2","#1") &&
            e.Pending[new("Steps",2,"")].Kind == "Removed", "Order positions count retained rows separately from removals");
        e.Reset();
        e.Remove("Rates",1);
        int id = e.Add("Rates",1);
        Require(e.Touched("Machines",1) && e.Pending[new("Rates",1,"")].Kind == "Removed" &&
            e.Pending[new("Rates",id,"")].Kind == "Added", "Re-added rate does not acquire removed row identity");
        e.Cancel();
        e.Rename(1,"B");
        Require(e.Pending.Count == 4 && e.Pending[new("Products",1,"Code")].Before == "A" &&
            e.Touched("Machines",2), "Track all references including programmatic edits");
    }

    private static void CommitWhileEditing()
    {
        var e = new Editor(Factory.Sample());
        var filling = new Cell("Rates", 1, "Speed");
        var packing = new Cell("Rates", 2, "Speed");
        var original = e.Committed;
        e.Set(filling, "120");
        Require(e.Preview.Output == 52800m && Factory.Calculate(original).Output == 48000m,
            "A valid unsaved edit changes only the preview");
        foreach (var text in new[] { "bad", "-1" })
        {
            e.Set(packing, text);
            long revision = e.Revision;
            Require(!e.Apply() && e.Revision == revision && ReferenceEquals(e.Committed, original) &&
                e.Held && e.Read(packing) == text && e.Preview.Output == 52800m,
                "A rejected edit keeps the committed settings, revision and last valid preview");
        }
        e.Set(packing, "115");
        Require(e.Apply() && !e.Dirty && Factory.Calculate(e.Committed).Output == 55200m && e.Preview.Output == 55200m,
            "Correcting the speed makes the new production figure committable");
        Require(e.Undo() && e.Dirty && e.Undo() && e.Held && e.Pending[packing].After == "-1" &&
            ReferenceEquals(e.Committed, original) && e.Preview.Output == 52800m,
            "Undoing apply and correction restores the earlier held preview and pending input");
        Require(e.Redo() && !e.Held && e.Redo() && !e.Dirty && e.Preview.Output == 55200m,
            "Redoing the correction and apply clears the error and pending changes");
    }

    private static void PartialApplication()
    {
        var e = new Editor(Factory.Sample());
        var filling = new Cell("Rates", 1, "Speed");
        var packing = new Cell("Rates", 2, "Speed");
        e.Set(filling, "120");
        e.Set(packing, "bad");
        Require(e.Apply(filling) && e.Committed.Rates.Single(r => r.Id == 1).Speed == 120m &&
            e.Committed.Rates.Single(r => r.Id == 2).Speed == 110m && e.Read(packing) == "bad" && e.Held &&
            e.Problems.Any(p => p.Table == "Rates" && p.Id == 2),
            "Partial application uses the accepted value of an unrelated invalid cell and keeps its input");
        string accepted = Documents.Export(e.Committed);
        Require(!e.Apply() && Documents.Export(e.Committed) == accepted && e.Read(packing) == "bad",
            "Rejected full application cannot overwrite an already accepted partial change");
        Require(e.Undo() && e.Committed.Rates.Single(r => r.Id == 1).Speed == 100m && e.Read(filling) == "120" &&
            e.Read(packing) == "bad" && e.Redo() && Documents.Export(e.Committed) == accepted,
            "An apply operation is one history entry and restores both accepted and pending state");
        e.Cancel();
        Require(!e.Held && e.Preview.Output == 52800m && e.Read(packing) == "110", "Cancel retains the accepted partial change");

        var subtree = new Editor(Factory.Sample());
        subtree.Set(new("Machines", 1, "Power"), "12");
        subtree.Set(filling, "120");
        subtree.Set(new("Machines", 2, "Uptime"), "bad");
        Require(subtree.Apply(new("Machines", 1, "")) && subtree.Committed.Machines.Single(m => m.Id == 1).Power == 12m &&
            subtree.Committed.Rates.Single(r => r.Id == 1).Speed == 120m && subtree.Read(new("Machines", 2, "Uptime")) == "bad",
            "Applying an equipment subtree includes its speed dictionary and retains another equipment's invalid input");
        Require(Factory.Calculate(subtree.Committed) is { Output: 52800m, Energy: 136m }, "Only the selected subtree changes accepted KPIs");
    }

    private static void SubtreeSnapshots()
    {
        foreach (int count in new[] { 2, 256 })
        {
            var ids = Enumerable.Range(1, count).ToArray();
            var draft = Factory.Sample() with
            {
                Steps = [new(1, 1, "Mix")],
                Machines = [.. ids.Select(id => new MachineRow(id, 1, "Machine", 100m, 1m))],
                Products = [new(1, "A", "One"), new(2, "B", "Two")],
                Rates = [.. ids.Select(id => new RateRow(id, id, "A", 1m)),
                         .. ids.Reverse().Select(id => new RateRow(count + id, id, "B", 2m))]
            };
            var e = new Editor(draft);
            var machine = new Cell("Machines", 1, "");
            var other = new Cell("Rates", 2, "Speed");
            e.Set(other, "bad");
            e.Set(new("Shifts", 1, "End"), "1080");
            e.Remove("Rates", count + 1);
            Require(e.Apply(machine) && e.Committed.Rates.SequenceEqual(draft.Rates.RemoveAt(2 * count - 1)) &&
                e.Committed.Shifts[0].End == 1020 && e.Held && e.Read(other) == "bad" && e.Pending.Count == 2,
                "Remove a committed child even when its parent survives and other tables reuse the ID");
            Require(e.Undo() && e.Committed.Rates.Length == 2 * count && e.Redo() &&
                e.Committed.Rates.Length == 2 * count - 1, "Restore both snapshots");
            int added = e.Add("Rates", 1);
            Require(e.Apply(machine) && e.Committed.Rates.Length == 2 * count &&
                e.Committed.Rates[^1] == new RateRow(added, 1, "B", 100m) && e.Read(other) == "bad",
                "Include a new child absent from the committed snapshot");
            e.Remove("Rates", 1);
            Require(!e.Apply(machine) && e.Conflicts.Any(p => p.Table == "Machines" && p.Id == 1) &&
                e.Committed.Rates[0] == draft.Rates[0], "A missing required speed blocks the whole subtree");
            Require(e.Undo(), "Revert removal");
            e.Remove("Breaks", 1);
            Require(!e.CanRedo && e.Apply(new("Shifts", 1, "")) && e.Committed.Breaks.IsEmpty &&
                e.Committed.Shifts[0].End == 1080 && e.Pending.Count == 1 && e.Pending.ContainsKey(other),
                "The new branch commits the shift and its break deletion while preserving an invalid rate");
        }
    }

    private static void ProductRename()
    {
        var e = new Editor(Factory.Sample());
        e.Rename(1, "B");
        bool Code(string code) => e.Working.Products.Single().Code == code && e.Working.Lines.All(l => l.Product == code) &&
            e.Working.Rates.All(r => r.Product == code);
        Require(Code("B") && !e.Held && e.Preview.Output == 48000m, "Rename changes the product and all dictionary references together");
        Require(e.Undo() && Code("A") && e.Redo() && Code("B"), "A product rename cannot split across undo or redo");
        Require(!e.Apply(new("Products", 1, "Code")) && e.Committed.Products.Single().Code == "A" && Code("B"),
            "Applying only the renamed product cannot publish broken references");
        Require(e.Apply() && e.Committed.Products.Single().Code == "B" && e.Committed.Rates.All(r => r.Product == "B") &&
            Documents.Import(Documents.Export(e.Committed)) is { } restored && Same(restored, e.Committed),
            "Whole application and JSON round trip preserve every renamed reference");

        var partial = new Editor(Factory.Sample());
        partial.Set(new("Products", 1, "Code"), "B");
        Require(partial.Held && !partial.Apply() && partial.Committed.Products.Single().Code == "A",
            "A direct code edit without its dependent references is rejected");
    }

    private static void IdentityAndHistory()
    {
        var isolated = new Editor(Factory.Sample());
        isolated.Remove("Steps", 1);
        isolated.Set(new("Steps", 2, "Name"), "Repack");
        Require(isolated.Apply(new("Steps", 2, "")) && isolated.Committed.Steps.Select(s => s.Id).SequenceEqual([1, 2])
            && isolated.Committed.Steps[1].Name == "Repack" && isolated.Working.Steps.Length == 1 && isolated.Dirty,
            "An uncommitted sibling deletion cannot move a committed step during a subtree update");
        var reordered = new Editor(Factory.Sample());
        reordered.MoveStep(2, -1);
        Require(reordered.Apply(new("Lines", 1, "")) && reordered.Committed.Steps.Select(s => s.Id).SequenceEqual([2, 1])
            && !reordered.Dirty, "Committing the parent includes its children's order and clears pending changes");
        var source = Factory.Sample();
        var mixed = new Editor(source with
        {
            Lines = source.Lines.Add(new(2, "Parallel", "A")),
            Steps = source.Steps.Insert(1, new(3, 2, "Other step")),
            Machines = source.Machines.Add(new(3, 3, "Other filler", 100m, 2m)),
            Rates = source.Rates.Add(new(3, 3, "A", 30m))
        });
        mixed.MoveStep(2, -1);
        Require(mixed.Apply(new("Lines", 1, "")) && !mixed.Dirty &&
            mixed.Committed.Steps.Select(s => s.Id).SequenceEqual([2, 3, 1]),
            "Interleaved lines keep their own slots when a line's steps change order");
        mixed.MoveStep(2, 1);
        mixed.Remove("Steps", 2);
        Require(mixed.Apply(new("Lines", 1, "")) && !mixed.Dirty &&
            mixed.Committed.Steps.Select(s => s.Id).SequenceEqual([1, 3]),
            "Committing a move with a deletion leaves no invisible order change");
        var upper = new Editor(source with { Products = [source.Products[0] with { Id = Factory.MaxId }] });
        Require(upper.Add("Products") <= Factory.MaxId && upper.Apply(), "A valid maximum key leaves room to add a product");
        var e = new Editor(Factory.Sample());
        e.Set(new("Machines", 1, "Name"), "Same name");
        e.Set(new("Machines", 2, "Name"), "Same name");
        e.Set(new("Rates", 1, "Speed"), "120");
        Require(e.Working.Rates.Single(r => r.Id == 2).Speed == 110m && e.Preview.Output == 52800m,
            "Identical display names cannot redirect an equipment setting");
        e.MoveStep(2, -1);
        Require(e.Working.Steps.Select(s => s.Id).SequenceEqual([2, 1]) && e.Preview.Output == 52800m &&
            e.Committed.Steps.Select(s => s.Id).SequenceEqual([1, 2]), "Step order is a draft edit, independent of calculation rank");
        Require(e.Undo() && e.Working.Steps.Select(s => s.Id).SequenceEqual([1, 2]) && e.Redo() &&
            e.Working.Steps.Select(s => s.Id).SequenceEqual([2, 1]), "Order changes are reversible by stable step identity");

        int added = e.Add("Machines", 1);
        Require(added > 2 && e.Working.Machines.Any(m => m.Id == added && m.StepId == 1) &&
            e.Working.Rates.Any(r => r.MachineId == added), "Adding equipment creates a usable product setting");
        var stale = new Cell("Machines", added, "Power");
        e.Remove("Machines", added);
        Require(e.Working.Machines.All(m => m.Id != added) && e.Working.Rates.All(r => r.MachineId != added),
            "Removing equipment removes its dependent speed rows");
        int replacement = e.Add("Machines", 1);
        string before = Documents.Export(e.Working);
        long revision = e.Revision;
        e.Set(stale, "999");
        Require(replacement != added && Documents.Export(e.Working) == before && e.Revision == revision,
            "A stale cell cannot update newly added equipment or create a history entry");
    }

    private static void BoundedHistory()
    {
        var e = new Editor(Factory.Sample());
        var name = new Cell("Machines", 1, "Name");
        for (int i = 1; i <= 81; i++) e.Set(name, $"Filler {i}");
        int undone = 0;
        while (e.Undo()) undone++;
        Require(undone == 80 && !e.CanUndo && e.CanRedo && e.Read(name) == "Filler 1" && e.Revision == 161,
            "Keep the last 80 operations and leave the revision alone at the undo boundary");
        e.Set(name, "Replacement");
        Require(!e.CanRedo && !e.Redo() && e.Revision == 162 && e.Read(name) == "Replacement",
            "A new edit after undo discards the old branch");
    }

    private static void HeldBeyondHistoryLimit()
    {
        var e = new Editor(Factory.Sample());
        var packing = new Cell("Rates", 2, "Speed");
        e.Set(new("Rates", 1, "Speed"), "120");
        e.Set(packing, "bad");
        // The last valid checkpoint will leave the window while its preview is still needed.
        for (int i = 0; i < 81; i++) e.Set(new("Machines", 1, "Name"), $"Line {i}");
        for (int i = 0; i < 80; i++)
            Require(e.Undo() && e.Held && e.Read(packing) == "bad" && e.Preview.Output == 52800m,
                "Invalid edits retain the preview even after the valid checkpoint expires");
        Require(!e.CanUndo && e.Redo() && e.Held && e.Preview.Output == 52800m, "Redo retains the preview");
        e.Set(packing, "115");
        Require(!e.Held && !e.CanRedo && e.Preview.Output == 55200m, "Correcting the value starts a new branch");
    }

    private static void ImportConflict()
    {
        var e = new Editor(Factory.Sample());
        string original = Documents.Export(e.Committed);
        long reading = e.Revision;
        e.Set(new("Rates", 1, "Speed"), "120");
        Require(!e.Load(original, reading) && e.Read(new("Rates", 1, "Speed")) == "120" && e.Preview.Output == 52800m,
            "A delayed file read cannot discard a newer edit");
        long edited = e.Revision;
        Require(!e.Load("{", edited) && e.Revision == edited && e.Read(new("Rates", 1, "Speed")) == "120",
            "Malformed JSON preserves the complete draft and revision");
        Require(e.Undo() && !e.Load(original, reading), "Returning to equal values does not revive a stale import revision");
        e.Set(new("Rates", 1, "Speed"), "120");
        Require(e.Apply(), "Prepare an accepted configuration for import");
        string saved = Documents.Export(e.Committed);
        Require(e.Load(saved, e.Revision) && Same(e.Committed, Documents.Import(saved)!) && !e.Held && e.Preview.Output == 52800m,
            "A current import reproduces the accepted configuration and output");
        e.UseBaseline();
        Require(Same(e.Baseline, e.Committed), "Selecting a comparison basis records the accepted values");
        e.Set(new("Rates", 1, "Speed"), "130");
        Require(e.Baseline.Rates.Single(r => r.Id == 1).Speed == 120m, "Subsequent edits cannot mutate the comparison basis");
    }

    private static void Sequences()
    {
        var e = new Editor(Factory.Sample());
        var random = new Random(164);
        decimal filling = 100m, packing = 110m;
        for (int step = 0; step < 32; step++)
        {
            int id = random.Next(1, 3);
            decimal speed = random.Next(40, 141);
            if (id == 1) filling = speed; else packing = speed;
            e.Set(new("Rates", id, "Speed"), speed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            decimal expected = Math.Min(filling, packing) * 480m;
            Require(!e.Held && e.Preview.Output == expected && e.Preview.Energy == 120m &&
                e.Preview.UnitCost == 3600m / expected, $"Seed 164 step {step}: full independent two-step arithmetic");
            Require(e.Preview.Steps.Single(s => s.StepId == 1).Bottleneck == (filling <= packing) &&
                e.Preview.Steps.Single(s => s.StepId == 2).Bottleneck == (packing <= filling),
                $"Seed 164 step {step}: all tied bottlenecks");
        }
        e.Cancel();
        Require(e.Preview.Output == 48000m && !e.Held, "A sequence of edits cancels to the accepted values");
    }

    private static Draft Rate(Draft draft, int id, decimal speed) => draft with
    {
        Rates = [.. draft.Rates.Select(r => r.Id == id ? r with { Speed = speed } : r)]
    };

    private static bool Same(Draft left, Draft right) => Documents.Export(left) == Documents.Export(right);

    private static void Reject(Draft draft, string? table, int id, string? field, string reason)
    {
        var issues = Factory.Validate(draft);
        Require(issues.Count != 0 && (table is null || issues.Any(p => p.Table == table && p.Id == id && p.Field == field)), reason);
        bool rejected = false;
        try { _ = Factory.Build(draft); }
        catch (ArgumentException) { rejected = true; }
        Require(rejected, reason + ": no accepted model");
    }
}
