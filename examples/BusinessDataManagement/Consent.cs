using System.ComponentModel.DataAnnotations;
using System.Numerics;
using Immutive.Invariants;

namespace BusinessDataManagement;

internal enum Permission { Reduce, Omit }
internal abstract record Choice;
internal sealed record Ask(Permission Permission, Choice Yes, Choice No) : Choice;
internal sealed record Resolve(int? Quantity) : Choice;

// An allocation is already valid for the SKU. Null here means removing the SKU,
// which requires both consent and a separate product remaining in the order.
[GenerateInvariantFactory]
internal sealed partial class OrderOffer
{
    [Range(1, 10_000)] public int Requested { get; }
    public Allocation? Assigned { get; }
    public bool Reduce { get; }
    public bool Omit { get; }
    public bool CanOmit { get; }
    [Range(1, 100)] public int Minimum { get; }
    [Range(1, 100)] public int Pack { get; }

    [Invariant(nameof(Assigned), nameof(Requested), nameof(Reduce))]
    private static bool WithinRequest(Allocation? a, int requested, bool reduce) =>
        a is null || a.Quantity == requested || (reduce && a.Quantity < requested);

    [Invariant(nameof(Assigned), nameof(Omit), nameof(CanOmit))]
    private static bool KeepOrder(Allocation? a, bool omit, bool canOmit) =>
        a is not null || (omit && canOmit);

    // The extra minimum applies only to a replacement, never the original order.
    [Invariant(nameof(Assigned), nameof(Requested), nameof(Minimum), nameof(Pack))]
    private static bool Lot(Allocation? a, int requested, int minimum, int pack) =>
        a is null || a.Quantity == requested || (a.Quantity >= minimum && pack > 0 && a.Quantity % pack == 0);
}

internal static class Consent
{
    internal static Choice Decide(int onHand, int reserved, int requested, bool canOmit) =>
        Decide(onHand, reserved, requested, canOmit, 1);

    internal static Choice Decide(int onHand, int reserved, int requested, bool canOmit, int minimum)
    {
        if (onHand is < 0 or > 100 || reserved < 0 || reserved > onHand || requested is < 1 or > 10_000)
            return new Resolve(null);

        // Compute the largest accepted quantity for each possible answer pattern.
        // No permission is inferred from stock. Zero is tested last, as omission.
        var table = new int?[4];
        int missing = table.Length;
        for (int q = Math.Min(requested, 100); q >= 0 && missing > 0; q--)
        {
            Allocation? assigned = null;
            if (q > 0 && !Allocation.TryCreate(onHand, reserved, q, out assigned, out _)) continue;
            for (int mask = 0; mask < table.Length; mask++)
            {
                if (table[mask].HasValue) continue;
                bool reduce = (mask & (1 << (int)Permission.Reduce)) != 0;
                bool omit = (mask & (1 << (int)Permission.Omit)) != 0;
                if (!OrderOffer.TryCreate(requested, assigned, reduce, omit, canOmit, minimum, 1, out _, out _)) continue;
                table[mask] = q;
                missing--;
            }
        }
        return QuestionTree.Build<int?, Choice>(table, q => new Resolve(q),
            (bit, yes, no) => new Ask((Permission)bit, yes, no));
    }
}

internal static class QuestionTree
{
    // One entry per complete bit vector. Exact search for at most eight unknown
    // Boolean facts. Earlier bits win ties. Counting every vector once gives
    // uniform weight to answers, not an estimate of actual customer behaviour.
    internal static TNode Build<T, TNode>(T[] outcomes, Func<T, TNode> leaf, Func<int, TNode, TNode, TNode> ask)
    {
        if (!BitOperations.IsPow2(outcomes.Length) || outcomes.Length > 256)
            throw new ArgumentException("Expected 2^n outcomes for 0..8 facts", nameof(outcomes));

        var memo = new Dictionary<(int, int, int), (int Cost, TNode Tree)?>();
        // First feasible budget minimizes maximum depth. Inside a budget minimize
        // total questions, letting either child spend all the remaining depth.
        for (int budget = 0; ; budget++)
            if (Best(0, outcomes.Length - 1, budget) is { } result) return result.Tree;

        (int Cost, TNode Tree)? Best(int knownYes, int unknown, int depth)
        {
            var key = (knownYes, unknown, depth);
            if (memo.TryGetValue(key, out var cached)) return cached;
            T value = outcomes[knownYes];
            int subset = unknown;
            while (subset != 0 && EqualityComparer<T>.Default.Equals(value, outcomes[knownYes | subset]))
                subset = (subset - 1) & unknown;
            if (subset == 0) return memo[key] = (0, leaf(value));
            if (depth == 0) return null;

            (int Cost, TNode Tree)? best = null;
            for (int bits = unknown; bits != 0; bits &= bits - 1)
            {
                int bit = BitOperations.TrailingZeroCount(bits);
                int remaining = unknown ^ (1 << bit);
                if (Best(knownYes | (1 << bit), remaining, depth - 1) is not { } yes ||
                    Best(knownYes, remaining, depth - 1) is not { } no) continue;
                int cost = (1 << BitOperations.PopCount((uint)unknown)) + yes.Cost + no.Cost;
                if (best is null || cost < best.Value.Cost)
                    best = (cost, ask(bit, yes.Tree, no.Tree));
            }
            return memo[key] = best;
        }
    }
}
