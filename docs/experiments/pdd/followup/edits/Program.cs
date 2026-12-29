using System.Text.Json;
using System.Diagnostics;
using Immutive.StructuralView;
using Immutive.ValueCollections;
using Pair = System.Collections.Generic.KeyValuePair<string, int>;

var cards = Cards().ToArray();
Check(cards.Length == 41, "input domain");
CheckValues(cards);
CheckOutputs(cards, args.Contains("--measure"));
CheckDifferences(cards);
await Schedules.CheckAsync();

static void Check(bool ok, string label)
{
    if (!ok) throw new InvalidOperationException(label);
}

// Independent model. Only two ASCII equivalence classes, each absent or present once.
static IEnumerable<Card> Cards()
{
    yield return new([]);
    foreach (var key in new[] { "BASE", "base", "SHIP", "ship" })
        foreach (int amount in new[] { 1, 2 })
        {
            var r = new Rate(key, amount);
            yield return new([r]);
            if (r.Slot == 1) continue;
            foreach (var id in new[] { "SHIP", "ship" })
                foreach (int fee in new[] { 1, 2 })
                {
                    var s = new Rate(id, fee);
                    yield return new([r, s]);
                    yield return new([s, r]);
                }
        }
}

static void CheckValues(Card[] cards)
{
    var keys = StringComparer.OrdinalIgnoreCase;
    var amounts = EqualityComparer<int>.Default;
    var reverse = Comparer<string>.Create((a, b) => keys.Compare(b, a));
    Pair[] writes = [new("BASE", 1), new("base", 2), new("SHIP", 1), new("ship", 2)];
    int traces = 0, equal = 0, changed = 0, orderOnly = 0, spellingOnly = 0;
    foreach (var x in cards)
    {
        var hash = new ValueHashDictionary<string, int>(x.Items, keys, amounts);
        var sorted = new ValueSortedArrayDictionary<string, int>(x.Items, reverse, keys, amounts);
        Check(hash.Equals(x.Map) && x.Map.Equals(sorted) && sorted.Equals(hash) &&
              hash.GetHashCode() == sorted.GetHashCode(), "representation");
        Check(!x.Map.Equals(new ValueDictionary<string, int>(x.Items, new Fold(), amounts)) &&
              !x.Map.Equals(new ValueDictionary<string, int>(x.Items, keys,
                  EqualityComparer<int>.Create((a, b) => a == b, a => a))), "comparer identity");
        foreach (var y in cards)
        {
            bool same = x.Amount(0) == y.Amount(0) && x.Amount(1) == y.Amount(1);
            Check(same == x.Map.Equals(y.Map) && same == y.Map.Equals(hash) &&
                  same == sorted.Equals(y.Map), "symmetric equality");
            if (!same) continue;
            equal++;
            Check(x.Map.GetHashCode() == y.Map.GetHashCode(), "hash congruence");
            if (!x.Rows.SequenceEqual(y.Rows))
            {
                changed++;
                if (x.Rows.Select(r => r.Id).Order().SequenceEqual(y.Rows.Select(r => r.Id).Order())) orderOnly++;
                if (x.Rows.Select(r => r.Slot).SequenceEqual(y.Rows.Select(r => r.Slot))) spellingOnly++;
            }
        }
        foreach (var a in writes)
            foreach (var b in writes)
            {
                var expected = new[] { x.Amount(0), x.Amount(1) };
                expected[Rate.Index(a.Key)] = a.Value;
                expected[Rate.Index(b.Key)] = b.Value;
                var sequential = x.Map.SetItem(a.Key, a.Value).SetItem(b.Key, b.Value);
                var batch = x.Map.SetItems([a, b]);
                var opposite = x.Map.SetItem(b.Key, b.Value).SetItem(a.Key, a.Value);
                Check(batch.Equals(sequential) && hash.SetItem(a.Key, a.Value).SetItem(b.Key, b.Value).Equals(batch) &&
                      sorted.SetItem(a.Key, a.Value).SetItem(b.Key, b.Value).Equals(batch), "batch update");
                Check(batch.Count == expected.Count(v => v.HasValue) &&
                      expected[0].GetValueOrDefault() == batch.GetValueOrDefault("base", 0) &&
                      expected[1].GetValueOrDefault() == batch.GetValueOrDefault("ship", 0), "independent last writer");
                Check(batch.Equals(opposite) == (Rate.Index(a.Key) != Rate.Index(b.Key) || a.Value == b.Value),
                      "commutation condition");
                Check(x.Map.Count == x.Rows.Length && x.Rows.All(r => x.Map[r.Id] == r.Amount), "snapshot");
                traces++;
            }
    }
    var collide = new Fold();
    var left = new ValueDictionary<string, int>([new("BASE", 1)], collide, amounts);
    var right = new ValueDictionary<string, int>([new("SHIP", 1)], collide, amounts);
    Check(!left.Equals(new ValueDictionary<string, int>([new("BASE", 1)], new Fold(), amounts)), "distinct instances same behavior");
    Check(left.GetHashCode() == right.GetHashCode() && !left.Equals(right), "hash collision");
    Console.WriteLine($"maps pairs={cards.Length * cards.Length} equal={equal} changedRows={changed} spellingOnly={spellingOnly} orderOnly={orderOnly} twoWrites={traces} collision=observed");
}

// Compare the observable outputs of a consumer of an ordinary dictionary in its supplied order.
static void CheckOutputs(Card[] cards, bool measure)
{
    static string Display(Card x) => string.Join("|", x.Rows.Select(r => $"{r.Id}={r.Amount}"));
    static Rate[] Reload(Card x) => JsonSerializer.Deserialize<Rate[]>(JsonSerializer.Serialize(x.Rows))!;
    var old = cards.Select(c => (card: c, total: c.Rows.Sum(r => r.Amount), display: Display(c), saved: Reload(c))).ToArray();
    string[] modes = ["always", "value", "per-output"];
    var times = modes.ToDictionary(m => m, _ => new List<double>());
    for (int pass = 0; pass < (measure ? 11 : 1); pass++)
        for (int i = 0; i < modes.Length; i++)
        {
            string mode = modes[(i + pass) % modes.Length];
            long start = Stopwatch.GetTimestamp();
            int totalRuns = 0, rowRuns = 0, wrongSum = 0, wrongDisplay = 0, wrongFile = 0;
            foreach (var x in old)
                foreach (var y in old)
                {
                    bool reuseSum = mode != "always" && x.card.Map.Equals(y.card.Map);
                    bool reuseRows = mode == "per-output" ? x.card.Rows.SequenceEqual(y.card.Rows) : reuseSum;
                    if (!reuseSum) totalRuns++;
                    if (!reuseRows) rowRuns++;
                    if ((reuseSum ? x.total : y.card.Rows.Sum(r => r.Amount)) != y.total) wrongSum++;
                    if ((reuseRows ? x.display : Display(y.card)) != y.display) wrongDisplay++;
                    if (!(reuseRows ? x.saved : Reload(y.card)).SequenceEqual(y.card.Rows)) wrongFile++;
                }
            if (pass >= 2) times[mode].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            Check(wrongSum == 0 && wrongFile == wrongDisplay && wrongFile == (mode == "value" ? 232 : 0), "output reuse " + mode + " " + wrongFile);
            if (pass == 0) Console.WriteLine($"{mode} totals={totalRuns} displaysAndSavesEach={rowRuns} missedTotal={wrongSum} missedDisplay={wrongDisplay} missedReload={wrongFile}");
        }
    if (measure)
        foreach (var mode in modes)
            Console.WriteLine($"{mode} medianMs={times[mode].Order().ElementAt(4):F3}");
}

static void CheckDifferences(Card[] cards)
{
    var line = StructureSchema.Define<Rate>("rate", b => b.Scalar("Amount", x => x.Amount));
    var schema = StructureSchema.Define<Card>("rates", b => b.Repeat("Rows", x => x.Rows, x => x.Id, line,
        StringComparer.OrdinalIgnoreCase, policyId: "ascii-rates"));
    // Keep the representative key as an observable field when raw spelling is significant.
    var exactLine = StructureSchema.Define<Rate>("persisted-rate", b =>
    {
        b.Scalar("Spelling", r => r.Id);
        b.Scalar("Amount", r => r.Amount);
    });
    var persisted = StructureSchema.Define<Card>("persisted", b => b.Repeat("Rows", x => x.Rows, x => x.Id, exactLine,
        StringComparer.OrdinalIgnoreCase, policyId: "ascii-rates"));
    static Rate Read(StructureNode node) =>
        new((string)node.Path[1].Key!, (int)node.EnumerateScalars().Single().Value!);
    int reordered = 0, omitted = 0, rawLoss = 0;
    foreach (var x in cards)
    {
        var tree = schema.Read(x);
        Check(tree.Values.Select(v => new Rate((string)v.Path[1].Key!, (int)v.Value!)).SequenceEqual(x.Rows),
            "read back exact row sequence");
        foreach (var y in cards)
        {
            var delta = schema.CompareTrees(tree, schema.Read(y)).Changes.ToArray();
            Check(persisted.Compare(x, y).HasChanges == !x.Rows.SequenceEqual(y.Rows), "spelling-aware diff");
            int[] commonX = x.Rows.Where(r => y.Amount(r.Slot) != null).Select(r => r.Slot).ToArray();
            int[] commonY = y.Rows.Where(r => x.Amount(r.Slot) != null).Select(r => r.Slot).ToArray();
            bool moved = !commonX.SequenceEqual(commonY);
            Check(delta.Count(d => d.Kind == StructureChangeKind.Reordered) == (moved ? 1 : 0), "order classification");
            foreach (int slot in new[] { 0, 1 })
            {
                var before = x.Amount(slot);
                var after = y.Amount(slot);
                var observed = delta.Where(d => d.Kind != StructureChangeKind.Reordered &&
                    Rate.Index((string)d.Path[1].Key!) == slot).Select(d => (StructureChangeKind?)d.Kind).SingleOrDefault();
                StructureChangeKind? expected = before == after ? null : before == null ? StructureChangeKind.Added :
                    after == null ? StructureChangeKind.Removed : StructureChangeKind.Modified;
                Check(observed == expected, "diff kind per key");
            }
            var patched = x.Rows.ToList();
            foreach (var d in delta.Where(c => c.Kind == StructureChangeKind.Removed))
            {
                var old = Read(d.Before!);
                Check(x.Rows[d.BeforeIndex!.Value] == old && y.Amount(old.Slot) == null && patched.Remove(old), "remove");
            }
            foreach (var d in delta.Where(c => c.Kind == StructureChangeKind.Modified))
            {
                var old = Read(d.Before!);
                var cur = Read(d.After!);
                Check(old.Slot == cur.Slot && old.Amount != cur.Amount, "modify");
                patched[patched.IndexOf(old)] = cur;
            }
            if (moved)
            {
                var d = delta.Single(c => c.Kind == StructureChangeKind.Reordered);
                Check(d.BeforeOrder.Cast<string>().Select(Rate.Index).SequenceEqual(commonX) &&
                      d.AfterOrder.Cast<string>().Select(Rate.Index).SequenceEqual(commonY), "survivor order");
                patched = d.AfterOrder.Cast<string>().Select(key =>
                    patched.Single(r => r.Slot == Rate.Index(key)) with { Id = key }).ToList();
                reordered++;
            }
            foreach (var d in delta.Where(c => c.Kind == StructureChangeKind.Added).OrderBy(c => c.AfterIndex))
            {
                var added = Read(d.After!);
                Check(y.Rows[d.AfterIndex!.Value] == added && x.Amount(added.Slot) == null, "add");
                patched.Insert(d.AfterIndex.Value, added);
            }
            Check(patched.Select(r => (r.Slot, r.Amount)).SequenceEqual(y.Rows.Select(r => (r.Slot, r.Amount))),
                "diff replay modulo comparer");
            if (!patched.SequenceEqual(y.Rows)) rawLoss++;
            if (delta.Length == 0 && !x.Rows.SequenceEqual(y.Rows)) omitted++;
        }
    }
    Check(omitted > 0 && reordered > 0 && rawLoss > 0, "lossy projection controls");
    Console.WriteLine($"trees pairs={cards.Length * cards.Length} reordered={reordered} deltaEmptyButRawChanged={omitted} exactReplayMisses={rawLoss} normalizedReplayMisses=0 explicitSpellingVerdictMisses=0");
}

internal sealed class Fold : IEqualityComparer<string>
{
    public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(x, y);
    public int GetHashCode(string _) => 0;
}

internal sealed record Rate(string Id, int Amount)
{
    internal static int Index(string id) => id switch
    {
        "BASE" or "base" => 0,
        "SHIP" or "ship" => 1,
        _ => throw new ArgumentException(id)
    };
    internal int Slot => Index(Id);
}

internal sealed class Card
{
    internal Rate[] Rows { get; }
    internal Pair[] Items { get; }
    internal ValueDictionary<string, int> Map { get; }
    internal int? Amount(int slot) => Rows.SingleOrDefault(r => r.Slot == slot)?.Amount;
    internal Card(Rate[] rates)
    {
        var input = rates.ToDictionary(r => r.Id, r => r.Amount);
        Items = input.ToArray();
        Rows = Items.Select(p => new Rate(p.Key, p.Value)).ToArray();
        Map = new(Items, StringComparer.OrdinalIgnoreCase, EqualityComparer<int>.Default);
    }
}
