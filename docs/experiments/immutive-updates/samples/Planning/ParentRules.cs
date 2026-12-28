using System.Collections.Immutable;

namespace Demo;

internal sealed partial class PlanTotals
{
    // The two implementations differ only in the threshold index. Neither
    // allocates an index until this snapshot needs a stricter closing time.
    private readonly UpperBoundIndex<Job, int>?[]? ends = mode == ValidationMode.Parent
        ? new UpperBoundIndex<Job, int>?[source.Teams.Length] : null;
    private readonly HandEndIndex?[]? manual = mode == ValidationMode.ParentHand
        ? new HandEndIndex?[source.Teams.Length] : null;

    internal PlanTotals? ForNextVersion(Plan next)
    {
        if (mode == ValidationMode.Compact)
            return new PlanTotals(next, mode)
            {
                compact = compact == null || next.Teams == source.Teams
                    ? compact : new CompactView(next, source, compact)
            };
        if (mode is ValidationMode.Derived or ValidationMode.DerivedTree)
            return new PlanTotals(next, mode) { view = view == null ? null : new DerivedView(next, view) };
        if (ends is null && manual is null) return null;
        var result = new PlanTotals(next, mode);
        for (int i = 0; i < Math.Min(source.Teams.Length, next.Teams.Length); ++i)
        {
            var old = source.Teams[i];
            var team = next.Teams[i];
            if (old.Id != team.Id || old.Jobs != team.Jobs) continue;
            result.counts[i] = counts[i];
            if (ends is not null) result.ends![i] = ends[i];
            if (manual is not null) result.manual![i] = manual[i];
        }
        return result;
    }

    private bool TryClosingChange(GridDraft draft, int close, List<Problem> errors)
    {
        for (int i = 0; i < source.Teams.Length; ++i)
        {
            var team = source.Teams[i];
            var id = new TeamId(team.Id);
            if (close >= source.Close && !draft.Touches(id)) continue;
            if (draft.Limit(team) is not int limit || limit is < 1 or > 99) return FallBack(errors);

            // Valid plans have <= 99 jobs/team (at least one worker each).
            // Keep the mask local to this sample and fall back if that changes.
            if (team.Jobs.Length > 128) return FallBack(errors);
            UInt128 late = 0;
            if (close < source.Close)
            {
                ReadOnlySpan<int> positions = ends is not null
                    ? (ends[i] ??= new(team.Jobs, static job => job.Window.End)).Above(team.Jobs, close)
                    : (manual![i] ??= new(team.Jobs)).Above(team.Jobs, close);
                late = AsMask(positions, team.Jobs.Length);
            }

            // All pending edits replace their original contribution. An end
            // can leave the selected set or enter it, even in an unaffected team.
            var change = new TeamDelta(0);
            if (draft.Jobs(id) is { } batch)
            {
                var reader = batch.ReadChanges(team.Jobs);
                while (reader.MoveNext())
                {
                    var (row, edit) = reader.Current;
                    if (row is null || reader.SourceIndex is not int pos) return FallBack(errors);
                    change.Add(row, edit);
                    if (!edit.HasEnd) continue;
                    int end = edit.GetEnd(row);
                    UInt128 bit = UInt128.One << pos;
                    late = end > close && end <= 60 ? late | bit : late & ~bit;
                }
            }

            // Enumerate only set bits, in the original order used by PlanRules.
            while (late != 0)
            {
                int position = (int)UInt128.TrailingZeroCount(late);
                late &= late - 1;
                var job = team.Jobs[position];
                int end = draft.GetRow(RowKey.Of(team, job)).GetEnd(job);
                PlanRules.ReportEnd(team, job, end, close, errors);
            }

            // No change in the sum or limit can break a previously valid rule.
            if (change.Workers is long difference && (difference != 0 || limit != team.Limit))
            {
                long total = (counts[i] ??= Sum(team.Jobs)) + difference;
                if (total > limit) PlanRules.ReportLimit(team, total, limit, errors);
            }
        }
        return true;
    }

    internal static UInt128 AsMask(ReadOnlySpan<int> positions, int count)
    {
        if (positions.IsEmpty) return 0;
        if (positions.Length == count) return UInt128.MaxValue >> (128 - count);
        UInt128 mask = 0;
        foreach (int position in positions) mask |= UInt128.One << position;
        return mask;
    }

    internal int PreparedTeams => ends?.Count(index => index is not null)
        ?? manual?.Count(index => index is not null) ?? 0;
}

// Specialized control: same storage, source guard, strict boundary and ties.
internal sealed class HandEndIndex
{
    private readonly ImmutableArray<Job> source;
    private readonly int[] values;
    private readonly int[] positions;

    internal HandEndIndex(ImmutableArray<Job> source)
    {
        this.source = source;
        values = new int[source.Length];
        positions = new int[source.Length];
        for (int i = 0; i < source.Length; ++i)
        {
            values[i] = source[i].Window.End;
            positions[i] = i;
        }
        Array.Sort(values, positions);
    }

    internal ReadOnlySpan<int> Above(ImmutableArray<Job> source, int close)
    {
        if (this.source != source) throw new ArgumentException("Index belongs to a different array.", nameof(source));
        if (values.Length == 0 || values[^1] <= close) return [];
        if (close < values[0]) return positions;
        int lo = 1, hi = values.Length - 1;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (values[mid] <= close) lo = mid + 1;
            else hi = mid;
        }
        return positions.AsSpan(lo);
    }
}
