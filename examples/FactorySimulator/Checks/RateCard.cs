using System.Collections.Immutable;
using System.Numerics;
using Immutive.StructuralView;
using Immutive.ValueCollections;

namespace RateCardExample;

// Stable row identity is independent of the mutable service code and the display order.
public sealed record Charge(int Id, decimal Amount);
public sealed record SiteCard(int Id, string Name, decimal Limit,
    ValueDictionary<string, Charge> Charges, ValueArray<int> Order);
public sealed record RateCard(decimal Limit, ValueArray<SiteCard> Sites);
public sealed record RateRow([property: StructureSchemaKey] int Id, string Code, decimal Amount);

public sealed class SiteRows
{
    [StructureSchemaKey] public int Id { get; }
    public string Name { get; }
    public decimal Limit { get; }
    public ImmutableArray<RateRow> Rates { get; }
    [StructureSchemaIgnore] public IEqualityComparer<string> CodeComparer { get; }
    [StructureSchemaIgnore] public IEqualityComparer<Charge> ChargeComparer { get; }

    public SiteRows(int id, string name, decimal limit, ImmutableArray<RateRow> rates,
        IEqualityComparer<string> codeComparer, IEqualityComparer<Charge> chargeComparer)
    {
        if (rates.Select(r => r.Id).Distinct().Count() != rates.Length ||
            rates.Select(r => r.Code).Distinct(codeComparer).Count() != rates.Length)
            throw new ArgumentException("Duplicate row ID or service code.");
        if (!WithinLimit(rates, limit))
            throw new ArgumentException("Site total exceeds its limit.");
        (Id, Name, Limit, Rates, CodeComparer, ChargeComparer) = (id, name, limit, rates, codeComparer, chargeComparer);
    }

    internal static bool WithinLimit(IEnumerable<RateRow> rates, decimal limit)
    {
        // Subtracting 1e-28m directly from 10m rounds back to 10m. Keep whole units
        // separate so the fractional difference always fits in 28 decimal places.
        if (limit < 0) return false;
        decimal units = decimal.Truncate(limit);
        decimal fraction = limit - units;
        foreach (var row in rates)
        {
            if (row.Amount < 0) return false;
            decimal whole = decimal.Truncate(row.Amount);
            if (whole > units) return false;
            units -= whole;
            fraction -= row.Amount - whole;
            if (fraction < 0)
            {
                if (units == 0) return false;
                units--;
                fraction += 1m;
            }
        }
        return true;
    }

    // Comparers are uneditable policy. Preserve them from the original, never infer from a code.
    [StructureFactory]
    public static SiteRows Replace(SiteRows original, int id, string name, decimal limit, ImmutableArray<RateRow> rates)
        => new(id, name, limit, rates, original.CodeComparer, original.ChargeComparer);
}

[GenerateStructureSchema("rate-card"), GenerateStructureEdits]
public sealed class RateCardRows
{
    public decimal Limit { get; }
    public ImmutableArray<SiteRows> Sites { get; }
    public RateCardRows(decimal limit, ImmutableArray<SiteRows> sites)
    {
        if (sites.Select(s => s.Id).Distinct().Count() != sites.Length)
            throw new ArgumentException("Duplicate site ID.");
        if (!SiteRows.WithinLimit(sites.SelectMany(s => s.Rates), limit))
            throw new ArgumentException("All-site total exceeds its limit.");
        (Limit, Sites) = (limit, sites);
    }
}

public static class RateCardMapping
{
    public static RateCardRows ToRows(RateCard card) => new(card.Limit, [.. card.Sites.Select(site =>
    {
        var byId = site.Charges.Select(pair => new RateRow(pair.Value.Id, pair.Key, pair.Value.Amount)).ToDictionary(row => row.Id);
        if (site.Order.Count != byId.Count || site.Order.Distinct().Count() != byId.Count || site.Order.Any(id => !byId.ContainsKey(id)))
            throw new ArgumentException("Order must contain each dictionary row ID exactly once.");
        return new SiteRows(site.Id, site.Name, site.Limit, [.. site.Order.Select(id => byId[id])],
            site.Charges.KeyComparer, site.Charges.ValueComparer);
    })]);

    public static RateCard ToCard(RateCardRows rows) => new(rows.Limit, new(rows.Sites.Select(site =>
        new SiteCard(site.Id, site.Name, site.Limit,
            new(site.Rates.Select(row => KeyValuePair.Create(row.Code, new Charge(row.Id, row.Amount))),
                site.CodeComparer, site.ChargeComparer), new(site.Rates.Select(row => row.Id))))));
}

internal static class RateCardCheck
{
    public static void Run()
    {
        int checks = 0;
        void Check(bool condition, string rule)
        {
            if (!condition) throw new InvalidOperationException(rule);
            checks++;
        }
        static SiteCard Site(int id, IEqualityComparer<string> comparer, string first, string second)
            => new(id, id == 1 ? "North" : "South", 30m,
                new([KeyValuePair.Create(first, new Charge(7, 10m)), KeyValuePair.Create(second, new Charge(8, 10m))],
                    comparer, EqualityComparer<Charge>.Create((left, right) => left == right, charge => charge.GetHashCode())), new([8, 7]));
        var original = new RateCard(40m, new([Site(1, StringComparer.OrdinalIgnoreCase, "BASE", "Extra"),
            Site(2, StringComparer.Ordinal, "BASE", "base")]));
        var rows = RateCardMapping.ToRows(original);
        // This test isolates construction failures from live input validation.
        var edit = RateCardRows.StructureSchema.BeginEdit(rows, validation: false);
        edit.EnableHistory(100);
        var north = edit.Fields.Sites.ByKey(1);
        var south = edit.Fields.Sites.ByKey(2);
        RateCardRows Build()
        {
            Check(edit.TryBuild(out var value, out var error, e => e is ArgumentException) && error == null,
                "Valid construction rejected");
            return value;
        }
        void Rejected(string fragment)
        {
            Check(!edit.TryBuild(out var failed, out var error, e => e is ArgumentException) && failed == null &&
                error is ArgumentException && error.Message.Contains(fragment), "Invalid build accepted or wrong constraint");
            Check(ReferenceEquals(edit.Original, rows) && original.Sites[0].Charges["base"].Amount == 10m,
                "Failed construction changed the original");
        }
        void RoundTrip(RateCardRows source)
        {
            var card = RateCardMapping.ToCard(source);
            var restored = RateCardMapping.ToRows(card);
            Check(source.Limit == restored.Limit, "Overall limit lost");
            Check(source.Sites.Select(s => s.Id).SequenceEqual(restored.Sites.Select(s => s.Id)), "Site order lost");
            foreach (var (before, after) in source.Sites.Zip(restored.Sites))
            {
                Check(before.Name == after.Name && before.Limit == after.Limit, "Site name or limit lost");
                Check(before.Rates.SequenceEqual(after.Rates), "Row identity, code spelling, amounts or order lost");
                Check(ReferenceEquals(before.CodeComparer, after.CodeComparer) && ReferenceEquals(before.ChargeComparer, after.ChargeComparer),
                    "Comparer policies lost");
            }
            Check(card.Sites[0].Charges.KeyComparer.Equals("BASE", "base") && !card.Sites[1].Charges.KeyComparer.Equals("BASE", "base"),
                "Per-site equality conflated");
        }
        RoundTrip(rows);
        Check(north.Rates.Keys().SequenceEqual([8, 7]) && south.Rates.Keys().SequenceEqual([8, 7]), "Explicit order not loaded");

        // Equal amounts and repeated child IDs must remain two cells under two different parents.
        north.Rates.ByKey(7).Amount.Set(9m);
        var changed = Build();
        Check(changed.Sites[0].Rates.Single(r => r.Id == 7).Amount == 9m &&
            north.Rates.ByKey(8).Amount.Value == 10m && south.Rates.ByKey(7).Amount.Value == 10m, "Wrong equal-valued row updated");
        RoundTrip(changed);
        Check(edit.Undo() && north.Rates.ByKey(7).Amount.Value == 10m, "Undo amount");
        Check(edit.Redo() && north.Rates.ByKey(7).Amount.Value == 9m, "Redo amount");
        edit.Revert();
        Check(!edit.HasChanges && ReferenceEquals(Build(), rows), "Cancel must restore original object");

        // Case-insensitive duplicates are rejected even when their amounts are identical.
        north.Rates.ByKey(8).Code.Set("base");
        Rejected("Duplicate");
        Check(north.Rates.ByKey(8).Code.Value == "base", "Rejected code was discarded");
        edit.Revert();
        Check(south.Rates.ByKey(7).Code.Value == "BASE" && south.Rates.ByKey(8).Code.Value == "base", "Ordinal pair lost");

        // A case-only rename preserves its exact representation; identity remains 7.
        north.Rates.ByKey(7).Code.Set("base");
        var renamed = RateCardMapping.ToCard(Build());
        Check(renamed.Sites[0].Charges.Keys.Contains("base", StringComparer.Ordinal) &&
            !renamed.Sites[0].Charges.Keys.Contains("BASE", StringComparer.Ordinal), "Key representative not preserved");
        RoundTrip(Build());
        Check(edit.Undo() && north.Rates.ByKey(7).Code.Value == "BASE", "Undo rename");
        Check(edit.Redo() && north.Rates.ByKey(7).Code.Value == "base", "Redo rename");
        edit.Revert();

        north.Rates.ByKey(7).Code.Set("EXPRESS");
        var newCode = RateCardMapping.ToCard(Build()).Sites[0].Charges;
        Check(!newCode.ContainsKey("BASE") && newCode["EXPRESS"].Id == 7 && newCode["EXPRESS"].Amount == 10m,
            "Renaming a dictionary key lost identity or retained the old key");
        Check(edit.Undo() && north.Rates.ByKey(7).Code.Value == "BASE", "Undo distinct rename");
        Check(edit.Redo() && north.Rates.ByKey(7).Code.Value == "EXPRESS", "Redo distinct rename");
        RoundTrip(Build());
        edit.Revert();

        // Removing a row invalidates its binding. Re-adding the same business code uses a fresh ID.
        var detached = north.Rates.ByKey(7).Amount;
        north.Rates.Remove(7);
        bool refused = false;
        try { detached.Set(1m); } catch (InvalidOperationException) { refused = true; }
        Check(refused, "Deleted row binding remained writable");
        north.Rates.Add(new RateRow(9, "BASE", 10m));
        north.Rates.Move(9, 0);
        north.Rates.ByKey(9).Amount.Set(8m);
        Check(north.Rates.Keys().SequenceEqual([9, 8]) && south.Rates.ByKey(7).Amount.Value == 10m, "Re-add identity or order wrong");
        RoundTrip(Build());
        Check(edit.Undo() && north.Rates.ByKey(9).Amount.Value == 10m, "Undo re-added amount");
        Check(edit.Undo() && north.Rates.Keys().SequenceEqual([8, 9]), "Undo move");
        Check(edit.Undo() && north.Rates.Keys().SequenceEqual([8]), "Undo add");
        Check(edit.Undo() && north.Rates.Keys().SequenceEqual([8, 7]), "Undo deletion restores original order");
        Check(edit.Redo() && edit.Redo() && edit.Redo() && edit.Redo() && north.Rates.Keys().SequenceEqual([9, 8]), "Redo sequence");
        edit.Revert();
        RoundTrip(Build());

        // Parent constraints are enforced on typed construction, not just in UI diagnostics.
        north.Rates.ByKey(7).Amount.Set(11m);
        Rejected("All-site");
        edit.Batch(f => { f.Limit.Set(41m); f.Sites.ByKey(1).Rates.ByKey(7).Amount.Set(11m); });
        Check(Build().Limit == 41m, "Dependent limit update failed");
        Check(edit.Undo(), "Undo parent repair");
        Rejected("All-site");
        Check(edit.Redo(), "Redo parent repair");
        RoundTrip(Build());
        edit.Revert();
        north.Rates.ByKey(7).Amount.Set(decimal.MaxValue);
        Rejected("Site total");
        edit.Revert();

        // A tiny charge still exceeds a full budget, whichever row is read first.
        const decimal tiny = 1e-28m;
        var over = original.Sites[0] with
        {
            Limit = 10m,
            Charges = original.Sites[0].Charges.SetItem("Extra", new Charge(8, tiny))
        };
        foreach (int[] order in new[] { new[] { 8, 7 }, new[] { 7, 8 } })
        {
            bool rejected = false;
            try { RateCardMapping.ToRows(new RateCard(40m, new([over with { Order = new(order) }]))); }
            catch (ArgumentException e) when (e.Message.Contains("Site total")) { rejected = true; }
            Check(rejected, $"Restoring row {order[0]} first hid an over-budget charge");

            north.Rates.Move(order[0], 0);
            north.Rates.ByKey(8).Amount.Set(tiny);
            north.Limit.Set(10m);
            Rejected("Site total");
            north.Limit.Revert();
            edit.Fields.Limit.Set(30m);
            Rejected("All-site");
            Check(north.Rates.ByKey(8).Amount.Value == tiny, "Rejected amount lost");
            north.Rates.ByKey(7).Amount.Set(9.9m);
            north.Rates.ByKey(8).Amount.Set(0.1m);
            north.Limit.Set(10m);
            RoundTrip(Build());
            edit.Revert();
        }

        // Independent check: add integer coefficients at a common scale without rounding.
        static BigInteger Scaled(decimal value)
        {
            var bits = decimal.GetBits(value);
            var coefficient = ((BigInteger)(uint)bits[2] << 64) + ((BigInteger)(uint)bits[1] << 32) + (uint)bits[0];
            return (value < 0 ? -coefficient : coefficient) * BigInteger.Pow(10, 28 - value.Scale);
        }
        decimal[] amounts = [decimal.MinValue, -tiny, -0.00m, 0m, tiny, 0.1m, 0.9m, 1m, 9.9m, 10m,
            decimal.MaxValue - 1m, decimal.MaxValue];
        foreach (decimal limit in amounts)
        foreach (decimal first in amounts)
        foreach (decimal second in amounts)
        {
            bool expected = first >= 0 && second >= 0 && Scaled(first) + Scaled(second) <= Scaled(limit);
            Check(SiteRows.WithinLimit([new(7, "BASE", first), new(8, "Extra", second)], limit) == expected,
                $"Wrong decision for {first} + {second} against {limit}");
        }

        // Individual sites fit. Summing their totals would overflow a decimal.
        edit.Batch(f =>
        {
            f.Limit.Set(decimal.MaxValue);
            var site = f.Sites.ByKey(1);
            site.Limit.Set(decimal.MaxValue);
            site.Rates.ByKey(7).Amount.Set(decimal.MaxValue - 10m);
        });
        Rejected("All-site");
        edit.Revert();

        north.Rates.ByKey(7).Amount.Set(21m);
        Rejected("Site total");
        edit.Revert();
        edit.Batch(f => { f.Sites.ByKey(1).Rates.ByKey(7).Amount.Set(11m); f.Sites.ByKey(2).Rates.ByKey(7).Amount.Set(9m); });
        Check(Build().Sites.Sum(s => s.Rates.Sum(r => r.Amount)) == 40m, "Balanced cross-site change rejected");
        Check(edit.Undo() && !edit.HasChanges && ReferenceEquals(Build(), rows), "One undo must restore both sites");
        Check(edit.Redo() && north.Rates.ByKey(7).Amount.Value == 11m && south.Rates.ByKey(7).Amount.Value == 9m,
            "One redo must restore both sites");
        edit.Revert();

        // Invalid external order cannot silently drop, duplicate, or guess a dictionary row.
        foreach (int[] invalidOrder in new[] { new[] { 7 }, new[] { 7, 7 }, new[] { 7, 99 } })
        {
            var bad = original with { Sites = new([original.Sites[0] with { Order = new(invalidOrder) }]) };
            bool rejected = false;
            try { RateCardMapping.ToRows(bad); } catch (ArgumentException) { rejected = true; }
            Check(rejected, "Invalid order accepted");
        }
        Check(ReferenceEquals(Build(), rows) && rows.Sites[0].Rates.Select(r => r.Id).SequenceEqual([8, 7]) &&
            original.Sites[0].Charges["BASE"].Amount == 10m, "Original changed after full sequence");
        Console.WriteLine($"PASS {checks} rate card assertions (mapping, comparers, identity, duplicates, rename, deletion/re-add, constraints, history, cancellation, order).");
    }
}
