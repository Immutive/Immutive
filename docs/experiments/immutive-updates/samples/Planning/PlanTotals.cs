using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Batch = Immutive.Updates.UpdateBatch<Demo.JobId, Demo.Job, Demo.JobChanges>;

namespace Demo;

internal enum ValidationMode { Scan, Delta, Hand, Parent, ParentHand, DerivedTree, Derived, Compact }

// The source plan has already passed all rules. Only count changes affect
// capacity. Unless closing moved earlier, only edited end times can exceed it.
internal struct TeamDelta(long workers) : IChangeFold<Job, JobChanges>
{
    public long? Workers = workers;
    public int LatestEnd;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(Job original, JobChanges edit)
    {
        if (edit.HasWorkers)
        {
            int count = edit.GetWorkers(original);
            Workers = count is >= 1 and <= 99 ? Workers + (count - original.Workers) : null;
        }
        if (edit.HasEnd) LatestEnd = Math.Max(LatestEnd, edit.GetEnd(original));
    }
}

// One immutable version only. Cache original totals, never the result of a preview.
internal sealed partial class PlanTotals(Plan source, ValidationMode mode)
{
    private readonly long?[] counts = mode == ValidationMode.Compact ? [] : new long?[source.Teams.Length];

    public bool TryValidate(Plan plan, GridDraft draft, List<Problem> errors)
    {
        if (!ReferenceEquals(source, plan) || errors.Count != 0) return false;
        if (draft.Close(plan) is not int close || close is < 1 or > 60) return false;
        if (mode == ValidationMode.Compact) return TryCompact(draft, close, errors);
        if (mode is ValidationMode.Derived or ValidationMode.DerivedTree) return TryDerived(draft, close, errors);
        if (draft.ChangesClose && mode is ValidationMode.Parent or ValidationMode.ParentHand)
            return TryClosingChange(draft, close, errors);
        if (close < plan.Close) return false;
        for (int i = 0; i < plan.Teams.Length; ++i)
        {
            var team = plan.Teams[i];
            var id = new TeamId(team.Id);
            if (!draft.Touches(id)) continue;
            if (draft.Limit(team) is not int limit || limit is < 1 or > 99) return FallBack(errors);
            long original = counts[i] ??= Sum(team.Jobs);
            var delta = new TeamDelta(original);
            if (draft.Jobs(id) is { } batch)
            {
                bool resolved = mode == ValidationMode.Hand
                    ? Hand(batch, team.Jobs, original, out delta)
                    : Fold(batch, team.Jobs, original, out delta);
                // The full rule emits time diagnostics in source order, even for
                // reverse-order input or an incomplete pair of times.
                if (!resolved || delta.LatestEnd > close) return FallBack(errors);
            }
            if (delta.Workers is long total && total > limit)
                PlanRules.ReportLimit(team, total, limit, errors);
        }
        return true;
    }

    private static bool FallBack(List<Problem> errors)
    {
        // TryValidate starts only with an empty list. Discard a previous team's
        // tentative diagnostics before replaying all rules in their original order.
        errors.Clear();
        return false;
    }

    private static long Sum(ImmutableArray<Job> rows)
    {
        long workers = 0;
        foreach (var row in rows) workers += row.Workers;
        return workers;
    }

    // Keep the two complete sparse loops visible to the disassembly comparison.
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool Fold(Batch batch, ImmutableArray<Job> rows, long workers, out TeamDelta result) =>
        batch.TryFold(rows, new TeamDelta(workers), out result);

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool Hand(Batch batch, ImmutableArray<Job> rows, long workers, out TeamDelta result)
    {
        var state = new TeamDelta(workers);
        foreach (var (row, edit) in batch.ReadChanges(rows))
        {
            if (row is null) { result = new TeamDelta(workers); return false; }
            if (edit.HasWorkers)
            {
                int value = edit.GetWorkers(row);
                state.Workers = value is >= 1 and <= 99 ? state.Workers + (value - row.Workers) : null;
            }
            if (edit.HasEnd) state.LatestEnd = Math.Max(state.LatestEnd, edit.GetEnd(row));
        }
        result = state;
        return true;
    }
}
