using System.Diagnostics;
using Immutive.Invariants;

namespace BusinessDataManagement;

internal static class DerivedChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Generated actions: " + message);
    }

    // Independent oracle: allow both items to share a replacement, or reduce or
    // omit either one. No calls to the offer factories or planner in the oracle.
    private static void CompareQuantities(Catalog catalog)
    {
        var draft = new Draft("West", [new(1, 1, 5), new(2, 2, 5)]);
        int cases = 0, feasible = 0;
        foreach (int a in new[] { 0, 1, 3, 5 })
        foreach (int b in new[] { 0, 1, 3, 5 })
        foreach (int extra in new[] { 0, 2, 5, 8, 10 })
        foreach (int min in new[] { 1, 2 })
        foreach (int pack in new[] { 1, 2, 3 })
        foreach (bool full in new[] { false, true })
        foreach (int mask in Enumerable.Range(0, 4))
        {
            var book = Book.Empty with { Reserved = Book.Empty.Reserved.Add(1, 40 - a).Add(2, 71 - b).Add(11, 47 - extra) };
            var policy = new SalesPolicy([new(1, 11, 1), new(2, 11, 1)], min, RequireAll: full, Pack: pack);
            var p = new SaleProblem(catalog, book, 0, draft, policy);
            var denied = new HashSet<string>();
            if ((mask & 1) != 0) denied.Add("substitute:1:11");
            if ((mask & 2) != 0) denied.Add("substitute:2:11");
            var model = p.Derive();
            var result = model.Find(model.Initial, denied, 512);

            IEnumerable<(int Units, int Extra, int Cost)> Possibilities(int free, int bit)
            {
                if (free == 5) { yield return (5, 0, 0); yield break; }
                if ((mask & bit) == 0) yield return (free, 5 - free, 1);
                if (full) yield break;
                int quantity = free / pack * pack;
                if (quantity >= min) yield return (quantity, 0, 3);
                yield return (0, 0, 10);
            }
            var possible = (from x in Possibilities(a, 1)
                            from y in Possibilities(b, 2)
                            let sub = x.Extra + y.Extra
                            where sub <= extra && x.Units + y.Units + sub > 0
                            select (x.Units, y.Units, sub, cost: x.Cost + y.Cost)).ToArray();
            if (possible.Length == 0) Check(result.Status == SearchStatus.Unreachable, "expected no plan");
            else
            {
                int best = possible.Min(x => x.cost);
                Check(result.Status == SearchStatus.Found && result.Cost == best, "oracle cost");
                var sale = result.Steps.Aggregate(model.Initial, (s, op) => Planner.Apply(s, op, model.Valid));
                Check(model.CanPublish(sale), "replay must produce a publishable document");
                var q = p.Quantities(sale);
                Check(possible.Contains((q.GetValueOrDefault(1), q.GetValueOrDefault(2), q.GetValueOrDefault(11), best)),
                    "oracle quantity");
                feasible++;
            }
            cases++;
        }
        Console.WriteLine($"PASS {cases} derived stock / minimum / pack / goal / refusal combinations, {feasible} feasible, oracle quantities and costs");
    }

    // Same document, facts, projection, engine and host. Only the predicate
    // in the generated factory changes. No graph or edge data for either case.
    private static void Permissions()
    {
        var quote = Quote.Create(24_767, true, 0, false, 20_000);
        Interview<Offer, Quote> Ask(Func<bool, bool, bool> accepts) => new(
            new Completion<Offer, Quote>(0, [], _ => quote, ["budget", "purchase-order"],
                (_, mask) => accepts((mask & 1) != 0, (mask & 2) != 0)));

        var either = Ask((a, b) => Either.TryCreate(a, b, out _, out _));
        var both = Ask((a, b) => Both.TryCreate(a, b, out _, out _));
        string Trace(Interview<Offer, Quote> i) => string.Join(" -> ", i.Steps.Select(x => x.Id));
        Console.WriteLine("OR:  " + Trace(either));
        Console.WriteLine("AND: " + Trace(both));
        Check(either.Question == "budget" && both.Question == "budget" &&
            either.Confirm() == null && both.Confirm() == null, "observations cannot be assumed");
        either.Answer(true);
        both.Answer(true);
        Check(either.Ready && both.Question == "purchase-order" && both.Confirm() == null, "OR vs AND");
        either.Back();
        both.Back();
        either.Answer(false);
        both.Answer(false);
        Check(either.Question == "purchase-order" && both.Status == SearchStatus.Unreachable &&
            both.Preview == null && both.Confirm() == null, "denied budget");
        either.Answer(true);
        Check(either.Ready && either.Confirm() != null && either.Confirm() == null, "alternative and replay");
        both.Back();
        both.Answer(true);
        both.Answer(true);
        Check(both.Ready && both.Confirm() != null, "both facts supplied");
        Console.WriteLine("PASS changing only OR to AND changes questions and recovery after refusal");
    }

    internal static void Run()
    {
        using var file = new TestFile();
        var store = new Store(file.Path);
        var catalog = store.Catalog;
        var policy = SalesPolicy.Standard();
        var request = new Draft("North", [new(1, 1, 13), new(2, 1, 28), new(3, 2, 3)]);
        foreach (int pack in new[] { 1, 3, 8, 41 })
        {
            var p = new SaleProblem(catalog, Book.Empty, 0, request, policy with { Pack = pack });
            var interview = new Interview<Offer, Quote>(p.Derive());
            Check(interview.Question == "substitute:1:11", "original quantity and substitute unaffected");
            interview.Answer(false);
            int count = 40 / pack * pack;
            Check(interview.Question == (count > 0 ? "reduce:1" : "omit:1") &&
                p.Quantities(interview.Preview!).GetValueOrDefault(1) == count, "largest legal witness");
            Console.WriteLine($"pack={pack} stock=40 proposed={count} after refusal " +
                string.Join(" -> ", interview.Steps.Where(x => !x.Done).Select(x => x.Id)));
        }

        var atLimit = new PlanSession(store, new Ledger(store), request, true, policy, 1);
        Check(atLimit.Stage == PlanStage.Limit && atLimit.Proposal == null && atLimit.Expanded == 1, "cutoff");
        var required = new SaleProblem(catalog, Book.Empty, 0, request, policy with { RequireAll = true });
        var model = required.Derive();
        var full = new Interview<Offer, Quote>(model);
        full.Answer(false);
        Check(full.Status == SearchStatus.Unreachable && full.Confirm() == null, "no partial shipment");
        var initial = model.Find(model.Initial, new HashSet<string>(), 512);
        var first = initial.Steps.First();
        var next = Planner.Apply(model.Initial, first, model.Valid);
        Check(!first.Requires(next), "cannot consume an old edge twice");
        Check(!model.CanPublish(next), "one yes cannot publish");
        Permissions();
        CompareQuantities(catalog);
        Measure(store);
    }

    private static void Measure(Store store)
    {
        foreach (int n in new[] { 1, 10, 100 })
        {
            var draft = new Draft("Load", [.. Enumerable.Range(1, 200)
                .Where(id => store.Catalog.Get(id)!.OnHand is > 0 and < 100).Take(n)
                .Select(id => new Line(id, id, 100))]);
            PlanSession Create() => new(store, new Ledger(store), draft, true, new SalesPolicy([], 1));
            var session = Create();
            int expanded = session.Expanded;
            var times = new List<double>();
            var allocations = new List<long>();
            for (int i = 0; i < 7; i++)
            {
                long start = Stopwatch.GetTimestamp();
                long before = GC.GetAllocatedBytesForCurrentThread();
                session = Create();
                allocations.Add(GC.GetAllocatedBytesForCurrentThread() - before);
                times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Check(session.Stage == PlanStage.Ask && session.Expanded == expanded, "deterministic planning");
            }
            for (int i = 0; i < n; i++)
            {
                Check(session.Stage == PlanStage.Ask, "no automatic consent");
                session.Answer(session.Token, true);
                Check(session.Expanded == 0, "reuse expected suffix");
            }
            Check(session.Stage == PlanStage.Review && session.Proposal!.Lines.Length == n, "review all lines");
            Console.WriteLine(FormattableString.Invariant(
                $"derived shortages={n} expanded={expanded} first_view_median_ms={times.Order().ElementAt(3):F3} bytes={allocations.Order().ElementAt(3)} questions={n}"));
        }
    }
}

[GenerateInvariantFactory]
internal sealed partial class Either
{
    public bool Budget { get; }
    public bool PurchaseOrder { get; }

    [Invariant(nameof(Budget), nameof(PurchaseOrder))]
    private static bool Allowed(bool a, bool b) => a || b;
}

[GenerateInvariantFactory]
internal sealed partial class Both
{
    public bool Budget { get; }
    public bool PurchaseOrder { get; }

    [Invariant(nameof(Budget), nameof(PurchaseOrder))]
    private static bool Allowed(bool a, bool b) => a && b;
}
