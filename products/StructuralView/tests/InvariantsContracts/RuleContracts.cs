#if !INVARIANTS_1_0
using Immutive.Invariants;
using System.ComponentModel.DataAnnotations;

namespace InvariantsContracts;

[GenerateInvariantFactory(GenerateRules = true)]
internal sealed partial record Sale
{
    public static readonly int Count = Sale.Rules.Count;

    [Range(1, 100)] public int Quantity { get; }
    public int Stock { get; }
    public int Budget { get; }

    [Invariant(nameof(Stock), nameof(Quantity), Code = "Limit")]
    private static bool Available(int stock, int quantity)
    {
        RuleContracts.StockCalls++;
        return quantity <= stock;
    }

    [Invariant(nameof(Quantity), nameof(Budget), Code = "Limit")]
    private static bool Affordable(int quantity, int budget)
    {
        RuleContracts.PriceCalls++;
        return quantity * 395L <= budget;
    }
}

[GenerateInvariantFactory(GenerateRules = true)]
internal sealed partial class Pool
{
    [Range(1, 64)] public int? Allocated { get; }
    [Range(1, 64)] public int Capacity { get; }
    public string Name { get; }

    [Invariant(nameof(Allocated), nameof(Capacity))]
    private static bool Fits(int? allocated, int capacity) => allocated is null || allocated <= capacity;

    [Invariant(nameof(Name))]
    private static bool Named(string name) => name.Length > 0;
}

[GenerateInvariantFactory(GenerateRules = true)]
internal sealed partial class Limits
{
    [Range(1, 3)] public int input { get; }
    public int result { get; }

    [Invariant(nameof(result), nameof(input), Code = "Pair")]
    private static bool First(int a, int b) => a > b;

    [Invariant(nameof(result), nameof(input), Code = "Pair")]
    private static bool Second(int a, int b) => a != 0 ? a + b > 2 : throw new ArithmeticException();
}

[GenerateInvariantFactory]
internal sealed partial class LegacyNames
{
    [Range(1, 2)] public int Input { get; }
    public int Rules { get; }
    public int Evaluate { get; }
}

internal static class RuleContracts
{
    internal static int StockCalls, PriceCalls;

    internal static void Run()
    {
        if (Sale.Count != 3 || LegacyNames.Create(1, 2, 3).Rules != 2)
            throw new Exception("Static initialization or existing model names changed.");
        if (Limits.Rules[1] == Limits.Rules[2] || Limits.Rules[1].IsSatisfied(new(2, 1)) != false ||
            Limits.Rules[2].IsSatisfied(new(2, 1)) != true || Limits.Rules[1].IsSatisfied(default) != false)
            throw new Exception("Identical codes and input names do not identify a rule.");
        try
        {
            default(Limits.Input).Evaluate();
            throw new Exception("An earlier range failure must not hide a throwing rule.");
        }
        catch (ArithmeticException) { }
        if (Pool.Rules[^1].IsSatisfied(default) != null || default(Pool.Input).Evaluate().Model != null)
            throw new Exception("A default input still needs full checks.");
        if (Sale.Rules is IList<InvariantRule<Sale.Input>> { IsReadOnly: false } ||
            Sale.Rules[1].Members is IList<string> { IsReadOnly: false } ||
            Sale.Rules is System.Collections.ICollection { SyncRoot: Array } ||
            Sale.Rules[1].Members is System.Collections.ICollection { SyncRoot: Array })
            throw new Exception("Shared declarations must not expose mutable storage.");
        var first = new Sale.Input(41, 40, 20_000);
        var affected = Sale.Rules.Single(rule => rule.Members.Contains(nameof(Sale.Budget)));
        if (affected.IsSatisfied(first) != true || StockCalls != 0 || PriceCalls != 1)
            throw new Exception("Checking the budget in isolation must not check stock.");
        var full = first.Evaluate();
        if (full.Model != null || full.Violations is not [{ Code: "Limit", Members: ["Stock", "Quantity"] }] ||
            StockCalls != 1 || PriceCalls != 2)
            throw new Exception("A passing rule cannot construct the model.");
        foreach (int q in new[] { int.MinValue, 0, 1, 39, 40, 41, 100, 101, int.MaxValue })
        foreach (int stock in new[] { 0, 40, 100 })
        foreach (int budget in new[] { 0, 15_548, int.MaxValue })
        {
            var input = new Sale.Input(q, stock, budget);
            bool?[] expected = [q is >= 1 and <= 100, q <= stock, q * 395L <= budget];
            if (!Sale.Rules.Select(r => r.IsSatisfied(input)).SequenceEqual(expected))
                throw new Exception("Keep declaration order and repeated codes.");
            var (model, violations) = input.Evaluate();
            if ((model != null) != expected.All(x => x == true) || (model != null && model.Quantity != q) ||
                violations.Count != expected.Count(x => x == false))
                throw new Exception("Unexpected full result.");
        }

        foreach (int? allocated in new int?[] { null, 0, 1, 64, 65 })
        foreach (int capacity in new[] { 0, 1, 32, 64, 65 })
        foreach (string? name in new string?[] { null, "", "API" })
        {
            var input = new Pool.Input(allocated, capacity, name);
            bool?[] expected = [allocated is null or >= 1 and <= 64, capacity is >= 1 and <= 64,
                name != null, allocated is null || allocated <= capacity, name == null ? null : name.Length > 0];
            if (!Pool.Rules.Select(r => r.IsSatisfied(input)).SequenceEqual(expected))
                throw new Exception("Distinguish null, failure and skipped rules.");
            var result = input.Evaluate();
            var rejected = Pool.Rules.Where((r, i) => expected[i] == false).ToArray();
            if ((result.Model != null) != (rejected.Length == 0) ||
                result.Violations.Count != rejected.Length ||
                result.Violations.Where((v, i) => v.Code != rejected[i].Code ||
                    !v.Members.SequenceEqual(rejected[i].Members)).Any())
                throw new Exception("Rule metadata and full diagnostics disagree.");
        }
        Console.WriteLine("Individual and full rule evaluation passed.");
    }
}
#endif
