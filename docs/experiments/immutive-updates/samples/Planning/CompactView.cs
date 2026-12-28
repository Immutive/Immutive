using System.Numerics;
using System.Runtime.CompilerServices;
using Shape = Demo.Structural.Rules.Shape;
using View = Demo.Structural;

namespace Demo;

internal sealed partial class PlanTotals
{
    private CompactView? compact;
    internal bool RangesReady => compact != null;
    internal int RecheckedRows => compact?.RecheckedRows ?? 0;

    private bool TryCompact(GridDraft draft, int close, List<Problem> errors)
    {
        // A validated source proves that the original rows are on time until
        // closing moves earlier. Build the range index only on that transition.
        close = Shape.Bound(default(View.Plan) with { Close = close });
        if (compact == null && close >= source.Close)
        {
            if (draft.TeamCount == 0) return true;
            if (counts.Length == 0) counts = new long?[source.Teams.Length];
            for (int i = 0; i < source.Teams.Length; ++i)
            {
                var team = source.Teams[i];
                if (!draft.Touches(new(team.Id))) continue;
                long total = counts[i] ??= CompactView.Sum(team);
                if (!CompactView.CheckTeam(team, draft, close, total, 0, errors))
                    return FallBack(errors);
            }
            return true;
        }
        if (compact == null)
        {
            compact = new CompactView(source);
            counts = []; // The range summaries now include the original totals.
        }
        return compact.Check(source, draft, close, errors) || FallBack(errors);
    }
}

// Borrow the validated arrays. All retained state is numeric, with no draft or
// back pointer to a previous version. The domain has at most 99 jobs per team.
internal sealed class CompactView
{
    // Validated times fit in one byte (0..60). Keep the range at 12 bytes:
    // two maxima, the maximum's positions, and one exact classification of
    // source rows for the interval [low, high). An empty interval never hits.
    private struct Range
    {
        internal byte Max, Second;
        private byte low, high;
        internal uint Ties;
        private uint mask;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Include(int value, int position)
        {
            if (value > Max)
            {
                Second = Max;
                Max = checked((byte)value);
                Ties = 1u << (position & 31);
            }
            else if (value == Max) Ties |= 1u << (position & 31);
            else if (value > Second) Second = checked((byte)value);
        }

        // Called only below Second. At least one row is late. The greatest
        // on-time end and least late end certify the entire mask, including
        // ties. Draft edits always apply to a copy of the result.
        internal uint Select(ReadOnlySpan<Job> jobs, int close, ref int reads)
        {
            if (low <= close && close < high) return mask;
            int lower = 0, upper = Max;
            uint late = 0;
            reads += jobs.Length;
            for (int j = 0; j < jobs.Length; j++)
            {
                int end = Shape.End(Read(jobs[j]));
                if (end <= close) lower = Math.Max(lower, end);
                else
                {
                    upper = Math.Min(upper, end);
                    late |= 1u << j;
                }
            }
            low = (byte)lower;
            high = (byte)upper;
            return mask = late;
        }
    }

    [InlineArray(4)]
    private struct Pages { private Range first; }

    private struct Group
    {
        internal long Total;
        internal int Max;
        internal Pages Jobs;
    }

    private readonly Group[] groups;
    private readonly Range[] blocks;
    private readonly Dictionary<TeamId, int> positions;
    private readonly int maximum;
    internal int RecheckedRows;

    private static View.Job Read(Job job) => new(job.Id, job.Workers, job.Window.End, 0);

    internal CompactView(Plan plan, Plan? previous = null, CompactView? cache = null)
    {
        groups = new Group[plan.Teams.Length];
        blocks = new Range[(groups.Length + 31) / 32];
        positions = new(groups.Length);
        for (int i = 0; i < groups.Length; i++)
        {
            var team = plan.Teams[i];
            positions.Add(new(team.Id), i);
            ref var group = ref groups[i];
            if (cache != null && previous != null && i < previous.Teams.Length &&
                team.Id == previous.Teams[i].Id && team.Jobs == previous.Teams[i].Jobs)
                group = cache.groups[i];
            else
            {
                var jobs = team.Jobs.AsSpan();
                for (int j = 0; j < jobs.Length; ++j)
                {
                    var row = Read(jobs[j]);
                    group.Total += Shape.Weight(row);
                    int end = Shape.End(row);
                    group.Jobs[j >> 5].Include(end, j);
                    group.Max = Math.Max(group.Max, end);
                }
            }
            blocks[i >> 5].Include(group.Max, i);
            maximum = Math.Max(maximum, group.Max);
        }
    }

    private UInt128 Late(Team team, int i, int close)
    {
        UInt128 late = 0;
        var jobs = team.Jobs.AsSpan();
        for (int start = 0; start < jobs.Length; start += 32)
        {
            // PlanStore serializes access to this version's source-only cache.
            ref var range = ref groups[i].Jobs[start >> 5];
            if (range.Max <= close) continue;
            uint positions = range.Second <= close ? range.Ties :
                range.Select(jobs.Slice(start, Math.Min(32, jobs.Length - start)), close, ref RecheckedRows);
            late |= (UInt128)positions << start;
        }
        return late;
    }

    internal static long Sum(Team team)
    {
        long sum = 0;
        foreach (var job in team.Jobs) sum += Shape.Weight(Read(job));
        return sum;
    }

    internal bool Check(Plan plan, GridDraft draft, int close, List<Problem> errors)
    {
        RecheckedRows = 0;
        if (draft.TeamCount == 0 && maximum <= close) return true;

        int size = draft.TeamCount == 0 ? 0 : blocks.Length;
        Span<uint> touched = size <= 256 ? stackalloc uint[size] : new uint[size];
        touched.Clear();
        var reader = draft.ReadTeams();
        while (reader.MoveNext())
        {
            if (!positions.TryGetValue(reader.Current, out int i)) return false;
            touched[i >> 5] |= 1u << (i & 31);
        }
        for (int b = 0; b < blocks.Length; b++)
        {
            int first = b << 5;
            ref readonly var block = ref blocks[b];
            uint candidates = size == 0 ? 0 : touched[b];
            if (block.Max > close)
            {
                if (block.Second <= close) candidates |= block.Ties;
                else
                    for (int i = first; i < Math.Min(first + 32, groups.Length); i++)
                        if (groups[i].Max > close) candidates |= 1u << (i & 31);
            }

            while (candidates != 0)
            {
                int i = first + BitOperations.TrailingZeroCount(candidates);
                candidates &= candidates - 1;
                var team = plan.Teams[i];
                UInt128 late = groups[i].Max > close ? Late(team, i, close) : 0;
                if (!CheckTeam(team, draft, close, groups[i].Total, late, errors)) return false;
            }
        }
        return true;
    }

    internal static bool CheckTeam(Team team, GridDraft draft, int close, long sum, UInt128 late, List<Problem> errors)
    {
        if (draft.Limit(team) is not int limit || limit is < 1 or > 99) return false;
        limit = Shape.Limit(default(View.Team) with { Id = team.Id, Limit = limit });
        if (draft.Jobs(new(team.Id)) is { } batch)
        {
            var edits = batch.ReadChanges(team.Jobs);
            while (edits.MoveNext())
            {
                var (row, edit) = edits.Current;
                if (row is null || edits.SourceIndex is not int pos) return false;
                int workers = edit.GetWorkers(row), end = edit.GetEnd(row);
                if (workers is < 1 or > 99 || end is < 0 or > 60) return false;
                var after = new View.Job(row.Id, workers, end, 0);
                sum += (long)Shape.Weight(after) - Shape.Weight(Read(row));
                var bit = UInt128.One << pos;
                late = Shape.End(after) > close ? late | bit : late & ~bit;
            }
        }

        while (late != 0)
        {
            int j = (int)UInt128.TrailingZeroCount(late);
            late &= late - 1;
            var job = team.Jobs[j];
            int end = draft.GetRow(RowKey.Of(team, job)).GetEnd(job);
            PlanRules.ReportEnd(team, job, end, close, errors);
        }
        if (sum > limit) PlanRules.ReportLimit(team, sum, limit, errors);
        return true;
    }
}
