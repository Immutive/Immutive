namespace Demo.Structural;

// Cache only the outer tree. A team needs three numbers, regardless of its row count.
internal readonly struct CompactSnapshot<P, T, J, Shape>
    where T : struct where J : struct where Shape : struct, IShape<P, T, J>
{
    private readonly Shared<T> teams;
    private readonly int bound;
    private readonly Cache root;
    internal Work Stats { get; }
    internal bool Valid => root != null && !root.Fails(bound);

    internal CompactSnapshot(P plan) : this(plan, default) { }

    private CompactSnapshot(P plan, CompactSnapshot<P, T, J, Shape> previous)
    {
        teams = Shape.Teams(plan);
        ArgumentNullException.ThrowIfNull(teams, "source");
        bound = Shape.Bound(plan);
        var work = new Work();
        root = Visit(teams.Root, previous.teams?.Root, previous.root, ref work);
        Stats = work;
    }

    internal CompactSnapshot<P, T, J, Shape> Update(P next) => new(next, this);

    // Only local copies are mutated. int.MinValue also works as the empty maximum:
    // no int bound can be smaller, and a real occurrence increments Hits.
    private record struct Group(long Sum, int Max, int Hits)
    {
        internal void Include(int end)
        {
            if (end > Max) { Max = end; Hits = 1; }
            else if (end == Max) Hits++;
        }
    }

    private abstract class Cache(int max, int over)
    {
        internal int Max => max;
        internal int Over => over;
        internal bool Fails(int close) => Over != 0 || Max > close;
    }

    private sealed class Pair(Cache left, Cache right)
        : Cache(Math.Max(left.Max, right.Max), left.Over + right.Over)
    {
        internal Cache Left => left;
        internal Cache Right => right;
    }

    private sealed class Page(Group[] items, int over) : Cache(Maximum(items), over)
    {
        internal Group[] Items => items;

        private static int Maximum(Group[] groups)
        {
            int max = int.MinValue;
            foreach (var group in groups) max = Math.Max(max, group.Max);
            return max;
        }
    }

    private static Cache Visit(Shared<T>.Node node, Shared<T>.Node? prior, Cache? saved, ref Work work)
    {
        if (ReferenceEquals(node, prior)) return saved!;
        if (node.Count != prior?.Count) { prior = null; saved = null; }
        if (node is Shared<T>.Branch branch)
        {
            var before = (Shared<T>.Branch?)prior;
            var pair = (Pair?)saved;
            var left = Visit(branch.Left, before?.Left, pair?.Left, ref work);
            var right = Visit(branch.Right, before?.Right, pair?.Right, ref work);
            return ReferenceEquals(left, pair?.Left) && ReferenceEquals(right, pair?.Right)
                ? pair! : new Pair(left, right);
        }

        var page = (Shared<T>.Page)node;
        var old = (Shared<T>.Page?)prior;
        var cache = (Page?)saved;
        int edit = old == null ? -1 : page.SingleEdit(old);
        int over = cache?.Over ?? 0;
        Group[]? items = cache == null ? new Group[page.Count] : null;
        for (int i = Math.Max(0, edit); i < (edit < 0 ? page.Count : edit + 1); ++i)
        {
            work.Teams++;
            var team = page[i];
            var rows = Shape.Rows(team);
            ArgumentNullException.ThrowIfNull(rows, "source");
            var previous = old == null ? default : old[i];
            var stored = cache == null ? default : cache.Items[i];
            var fresh = Refresh(rows.Root, old == null ? null : Shape.Rows(previous).Root, stored, ref work);
            // The number of over-limit teams is enough to prune the page. Read the
            // limits themselves from the matching input versions, never from a cache.
            if (old != null && stored.Sum > Shape.Limit(previous)) over--;
            if (fresh.Sum > Shape.Limit(team)) over++;
            if (cache != null && stored == fresh) continue;
            items ??= (Group[])cache!.Items.Clone();
            items[i] = fresh;
        }
        if (items == null && over == cache!.Over) return cache!;
        return new Page(items ?? cache!.Items, over);
    }

    private static Group Refresh(Shared<J>.Node rows, Shared<J>.Node? prior, Group group, ref Work work)
    {
        if (ReferenceEquals(rows, prior)) return group;
        if (rows.Count != prior?.Count)
        {
            prior = null;
            group = new Group(0, int.MinValue, 0);
        }
        Adjust(rows, prior, ref group, ref work);
        // Keep the old maximum until every changed slot has been seen. Another
        // edit can restore a tie or move the maximum to a different page.
        if (group.Hits == 0 && rows.Count != 0)
        {
            group.Max = int.MinValue;
            RebuildMaximum(rows, ref group, ref work);
        }
        return group;
    }

    private static void Adjust(Shared<J>.Node node, Shared<J>.Node? prior, ref Group group, ref Work work)
    {
        if (ReferenceEquals(node, prior)) return;
        if (node is Shared<J>.Branch branch)
        {
            var before = (Shared<J>.Branch?)prior;
            Adjust(branch.Left, before?.Left, ref group, ref work);
            Adjust(branch.Right, before?.Right, ref group, ref work);
            return;
        }

        var page = (Shared<J>.Page)node;
        var old = (Shared<J>.Page?)prior;
        int edit = old == null ? -1 : page.SingleEdit(old);
        for (int i = Math.Max(0, edit); i < (edit < 0 ? page.Count : edit + 1); ++i)
        {
            work.Rows++;
            var row = page[i];
            int weight = Shape.Weight(row), end = Shape.End(row);
            if (old == null) group.Sum += weight;
            else
            {
                var before = old[i];
                int previousWeight = Shape.Weight(before), previousEnd = Shape.End(before);
                if (weight == previousWeight && end == previousEnd) continue;
                work.ChangedRows++;
                group.Sum += (long)weight - previousWeight;
                if (end == previousEnd) continue;
                if (previousEnd == group.Max) group.Hits--;
            }
            group.Include(end);
        }
    }

    private static void RebuildMaximum(Shared<J>.Node node, ref Group group, ref Work work)
    {
        if (node is Shared<J>.Branch branch)
        {
            RebuildMaximum(branch.Left, ref group, ref work);
            RebuildMaximum(branch.Right, ref group, ref work);
            return;
        }
        var page = (Shared<J>.Page)node;
        work.Rows += page.Count;
        for (int i = 0; i < page.Count; ++i) group.Include(Shape.End(page[i]));
    }

    internal Work Report<S>(ref S sink) where S : struct, ISink
    {
        if (root == null) throw new InvalidOperationException("Capture a plan first.");
        var work = new Work();
        ReportTeams(root, teams.Root, 0, ref sink, ref work);
        return work;
    }

    private void ReportTeams<S>(Cache node, Shared<T>.Node source, int offset, ref S sink, ref Work work)
        where S : struct, ISink
    {
        if (!node.Fails(bound)) return;
        if (node is Pair pair)
        {
            var branch = (Shared<T>.Branch)source;
            ReportTeams(pair.Left, branch.Left, offset, ref sink, ref work);
            ReportTeams(pair.Right, branch.Right, offset + branch.Left.Count, ref sink, ref work);
            return;
        }

        var page = (Shared<T>.Page)source;
        var items = ((Page)node).Items;
        for (int i = 0; i < page.Count; i++)
        {
            work.Teams++;
            var team = page[i];
            var state = items[i];
            // Ties and swaps can preserve every cached number. Read current rows in
            // source order only for teams with at least one late row.
            if (state.Max > bound) ReportRows(Shape.Rows(team).Root, offset + i, 0, ref sink, ref work);
            int limit = Shape.Limit(team);
            if (state.Sum > limit) sink.Over(offset + i, state.Sum, limit);
        }
    }

    private void ReportRows<S>(Shared<J>.Node node, int team, int offset, ref S sink, ref Work work)
        where S : struct, ISink
    {
        if (node is Shared<J>.Branch branch)
        {
            ReportRows(branch.Left, team, offset, ref sink, ref work);
            ReportRows(branch.Right, team, offset + branch.Left.Count, ref sink, ref work);
            return;
        }
        var page = (Shared<J>.Page)node;
        work.Rows += page.Count;
        for (int i = 0; i < page.Count; ++i)
        {
            int end = Shape.End(page[i]);
            if (end > bound) sink.Late(team, offset + i, end, bound);
        }
    }
}
