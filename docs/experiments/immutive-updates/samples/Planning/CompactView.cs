using System.Numerics;
using System.Runtime.CompilerServices;
using Shape = Demo.Structural.Rules.Shape;
using View = Demo.Structural;

namespace Demo;

internal sealed partial class PlanTotals
{
    private CompactView? compact;

    private bool TryCompact(GridDraft draft, int close, List<Problem> errors)
    {
        compact ??= new CompactView(source);
        return compact.Check(source, draft, close, errors) || FallBack(errors);
    }
}

// Borrow the validated arrays. All retained state is numeric, with no draft or
// back pointer to a previous version. The domain has at most 99 jobs per team.
internal sealed class CompactView
{
    // One 32-bit mask per range. Above the runner-up, the mask is the exact
    // result. Below it we recheck the original values in this range only.
    // Zero is a safe empty sentinel here (the grid's bounds start at one).
    private struct Range
    {
        internal int Max, Second;
        internal uint Ties;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Include(int value, int position)
        {
            if (value > Max)
            {
                Second = Max;
                Max = value;
                Ties = 1u << (position & 31);
            }
            else if (value == Max) Ties |= 1u << (position & 31);
            else if (value > Second) Second = value;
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
            ref readonly var range = ref groups[i].Jobs[start >> 5];
            if (range.Max <= close) continue;
            if (range.Second <= close)
                late |= (UInt128)range.Ties << start;
            else
                for (int j = start; j < Math.Min(start + 32, jobs.Length); ++j)
                    if (Shape.End(Read(jobs[j])) > close) late |= UInt128.One << j;
        }
        return late;
    }

    internal bool Check(Plan plan, GridDraft draft, int proposedClose, List<Problem> errors)
    {
        // The generated scalar accessors only read the bound and limit. We do
        // not construct a second graph just to pass those two numbers.
        int close = Shape.Bound(default(View.Plan) with { Close = proposedClose });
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
                if (draft.Limit(team) is not int limit || limit is < 1 or > 99) return false;
                limit = Shape.Limit(default(View.Team) with { Id = team.Id, Limit = limit });
                var late = groups[i].Max > close ? Late(team, i, close) : 0;
                long sum = groups[i].Total;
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
            }
        }
        return true;
    }
}
