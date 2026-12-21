using System.Globalization;
using Immutive.StructuralView.Inputs;

namespace Immutive.StructuralView.Editing;

public abstract partial class EditRowView
{
    private readonly List<(string Id, bool Descending)> sorts = [];
    private readonly List<string> groups = [];
    private readonly Dictionary<string, (string Text, Predicate<object?> Matches)> filters = [];
    private readonly HashSet<GroupPath> collapsed = [];
    private readonly Dictionary<object, (string Label, int Count, bool Collapsed, object Id)[]> headings = [];
    private CultureInfo culture = CultureInfo.CurrentCulture;
    private Dictionary<string, ParseCondition>? columns;
    private protected bool HasQuery => sorts.Count + groups.Count + filters.Count != 0;

    /// <summary>Raised synchronously for a header operation. Observe the session separately for draft changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether a schema field ID is a supported scalar with copy access throughout the latest projection.</summary>
    public bool CanQuery(string id)
    {
        if (columns == null)
        {
            if (FirstRow() is not { } row) return false;
            var reader = new ColumnReader(null, []);
            reader.Read(row);
            columns = reader.Columns;
        }
        return columns.ContainsKey(id);
    }

    /// <summary>One-based priority. Negative means descending, zero means unsorted.</summary>
    public int SortPriority(string id)
    {
        int index = sorts.FindIndex(s => s.Id == id);
        return index < 0 ? 0 : (sorts[index].Descending ? -1 : 1) * (index + 1);
    }

    /// <summary>Order by a schema field ID. Append keeps other priorities. Pass null to remove this key.
    /// Null values come first in ascending order. Equal values retain the underlying query order.</summary>
    public void Sort(string id, bool? descending, bool append = false)
    {
        if (descending.HasValue && !CanQuery(id)) throw new ArgumentException("Unavailable column.", nameof(id));
        if (descending.HasValue && !append) sorts.Clear();
        int index = sorts.FindIndex(s => s.Id == id);
        if (descending == null)
        {
            if (index < 0) return;
            sorts.RemoveAt(index);
        }
        else if (index < 0) sorts.Add((id, descending.Value));
        else sorts[index] = (id, descending.Value);
        Notify();
    }

    /// <summary>Return the accepted input for the field, or an empty string if there is no filter.</summary>
    public string FilterText(string id) => filters.GetValueOrDefault(id).Text ?? "";

    /// <summary>Filter by a typed comparison (=, !=, &lt;, &lt;=, &gt;, &gt;=), null, !null or a ~substring.
    /// Empty input clears the filter. Invalid input returns false without replacing the condition.</summary>
    public bool Filter(string id, string? expression)
    {
        if (string.IsNullOrEmpty(expression))
        {
            if (!filters.Remove(id)) return true;
        }
        else
        {
            if (!CanQuery(id) || columns![id](expression, culture) is not { } predicate) return false;
            filters[id] = (expression, predicate);
        }
        Notify();
        return true;
    }

    /// <summary>One-based grouping depth for a schema field ID, or zero if ungrouped.</summary>
    public int GroupPriority(string id) => groups.IndexOf(id) + 1;

    /// <summary>Append or remove a grouping level. Groups follow first occurrence after sorting.</summary>
    public void GroupBy(string id, bool enabled)
    {
        if (enabled == groups.Contains(id)) return;
        if (enabled)
        {
            if (!CanQuery(id)) throw new ArgumentException("Unavailable column.", nameof(id));
            groups.Add(id);
        }
        else groups.Remove(id);
        collapsed.Clear();
        Notify();
    }

    /// <summary>Toggle a projected row's group at a zero-based depth. The default selects the innermost visible group.</summary>
    public void ToggleGroup(object key, int level = -1)
    {
        var path = Groups(key);
        if (level == -1) level = path.Count - 1;
        if ((uint)level >= (uint)path.Count) throw new ArgumentOutOfRangeException(nameof(level));
        var id = (GroupPath)path[level].Id;
        if (!collapsed.Add(id)) collapsed.Remove(id);
        Notify();
    }

    /// <summary>Clear header filters, sorting, grouping and collapse state. The host's base query remains in effect.</summary>
    public void Clear()
    {
        if (!HasQuery) return;
        filters.Clear();
        sorts.Clear();
        groups.Clear();
        collapsed.Clear();
        Notify();
    }

    internal IReadOnlyList<(string Label, int Count, bool Collapsed, object Id)> Groups(object key) =>
        headings.GetValueOrDefault(key) ?? [];

    internal string? HostGroup(object key) =>
        Groups(key) is [{ Id: GroupPath path }, ..] ? path.Parent?.Value as string : null;

    private void Notify()
    {
        headings.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // Paths use typed values, including null. Labels are not unique and may change with culture.
    // 表示名は重複し、カルチャでも変わる。折り畳みの識別には親と型付きの値を使う。
    private sealed record GroupPath(GroupPath? Parent, string? Field, object? Value);
    private readonly record struct Entry<K, F>((K Key, F Fields, string? Group) Row, object?[] Values);

    private protected IEnumerable<(K Key, F Fields, string? Group)> Evaluate<K, F>(
        IEnumerable<(K Key, F Fields, string? Group)> source, Func<EditMember, EditAccess>? access, bool project)
        where K : notnull
    {
        // Visit once per row, reading only the active keys. A denied cell disables that
        // column for the entire projection, before it can affect membership, order or counts.
        if (project) headings.Clear();
        if (!HasQuery)
        {
            // No header operation: preserve streaming and avoid allocating a value vector for every match.
            var available = new ColumnReader(access, []);
            bool first = true;
            foreach (var row in source)
            {
                if (first || access != null) available.Read(row.Fields as IEditFields);
                first = false;
                yield return row;
            }
            columns = available.Columns;
            yield break;
        }

        var indexes = filters.Keys.Concat(sorts.Select(s => s.Id)).Concat(groups)
            .Distinct().Index().ToDictionary(p => p.Item, p => p.Index);
        var reader = new ColumnReader(access, indexes);
        var data = source.Select(row => new Entry<K, F>(row, reader.Read(row.Fields as IEditFields))).ToArray();
        if (project) columns = reader.Columns;
        if (data.Length == 0) yield break;
        if (reader.Columns.Count == 0 || indexes.Keys.Any(id => !reader.Columns.ContainsKey(id)))
        {
            // A computed value may become unavailable between projections. Do not
            // treat a failed getter as an actual null for sorting or filtering.
            foreach (var id in indexes.Keys)
                if (!reader.Columns.ContainsKey(id))
                {
                    columns?.Remove(id);
                    filters.Remove(id);
                }
            sorts.RemoveAll(s => !reader.Columns.ContainsKey(s.Id));
            if (groups.RemoveAll(id => !reader.Columns.ContainsKey(id)) > 0) collapsed.Clear();
            headings.Clear();
        }
        var result = data.AsEnumerable();
        foreach (var (id, filter) in filters)
        {
            int index = indexes[id];
            result = result.Where(item => filter.Matches(item.Values[index]));
        }

        IOrderedEnumerable<Entry<K, F>>? ordered = null;
        var comparer = Comparer<object?>.Create((a, b) => Compare(a, b, culture));
        foreach (var (id, descending) in sorts)
        {
            int index = indexes[id];
            ordered = ordered == null
                ? descending ? result.OrderByDescending(i => i.Values[index], comparer) : result.OrderBy(i => i.Values[index], comparer)
                : descending ? ordered.ThenByDescending(i => i.Values[index], comparer) : ordered.ThenBy(i => i.Values[index], comparer);
        }
        result = ordered ?? result;
        if (groups.Count == 0)
        {
            if (ordered != null && data.Any(r => r.Row.Group != null))
                result = result.GroupBy(r => r.Row.Group).SelectMany(g => g);
            foreach (var item in result) yield return item.Row;
            yield break;
        }

        var path = new (string Label, int Count, bool Collapsed, object Id)[groups.Count];
        if (!data.Any(r => r.Row.Group != null))
        {
            foreach (var row in Group(result, 0, new(null, null, null), null)) yield return row;
            yield break;
        }
        foreach (var outer in result.GroupBy(r => r.Row.Group))
            foreach (var row in Group(outer, 0, new(null, null, outer.Key), outer.Key))
                yield return row;

        IEnumerable<(K Key, F Fields, string? Group)> Group(
            IEnumerable<Entry<K, F>> rows,
            int depth, GroupPath parent, string? caption)
        {
            string field = groups[depth];
            int index = indexes[field];
            foreach (var bucket in rows.GroupBy(r => r.Values[index]))
            {
                var id = new GroupPath(parent, field, bucket.Key);
                bool closed = project && collapsed.Contains(id);
                string label = bucket.Key == null ? "null" : Scalar<object>.Format(bucket.Key, culture);
                path[depth] = (label, bucket.Count(), closed, id);
                string title = (caption == null ? "" : caption + " / ") + (closed ? "▸ " : "") +
                    $"{label} ({bucket.Count()})";
                if (!closed && depth + 1 < groups.Count)
                {
                    foreach (var row in Group(bucket, depth + 1, id, title)) yield return row;
                }
                else
                {
                    var levels = project ? path[..(depth + 1)] : [];
                    foreach (var item in bucket)
                    {
                        if (project) headings[item.Row.Key] = levels;
                        yield return (item.Row.Key, item.Row.Fields, title);
                        if (closed) break;
                    }
                }
            }
        }
    }

    private static int Compare(object? a, object? b, CultureInfo culture) =>
        a is string left && b is string right ? culture.CompareInfo.Compare(left, right) :
        Comparer<object?>.Default.Compare(a, b);

    private delegate Predicate<object?>? ParseCondition(string text, CultureInfo culture);

    private static Predicate<object?>? Parse<V>(string text, CultureInfo culture)
    {
        if (text == "null") return value => value == null;
        if (text == "!null") return value => value != null;
        if (text.StartsWith('~'))
        {
            if (typeof(V) != typeof(string)) return null;
            string part = text[1..];
            return value => value is string s && culture.CompareInfo.IndexOf(s, part, CompareOptions.IgnoreCase) >= 0;
        }
        string op = text.StartsWith(">=", StringComparison.Ordinal) || text.StartsWith("<=", StringComparison.Ordinal) ||
            text.StartsWith("!=", StringComparison.Ordinal) ? text[..2] : text[0] is '=' or '<' or '>' ? text[..1] : "";
        var (success, value) = Scalar<V>.Parse(text[op.Length..], culture);
        if (!success) return null;
        object? expected = value;
        return actual =>
        {
            if (actual == null) return op == "!=";
            int order = Compare(actual, expected, culture);
            return op switch
            {
                ">" => order > 0, ">=" => order >= 0, "<" => order < 0, "<=" => order <= 0,
                "!=" => order != 0, _ => order == 0
            };
        };
    }

    // Visit generated fields rather than inspecting model properties via reflection.
    private sealed class ColumnReader(Func<EditMember, EditAccess>? access, Dictionary<string, int> indexes) : IEditVisitor
    {
        internal Dictionary<string, ParseCondition> Columns { get; } = [];
        private bool first = true;
        private object?[] values = [];
        internal object?[] Read(IEditFields? fields)
        {
            values = indexes.Count == 0 ? [] : new object?[indexes.Count];
            fields?.Visit(this);
            first = false;
            return values;
        }

        private bool allowed = true;
        private bool Accept<V>(EditMember member, out int index)
        {
            index = -1;
            if (!Scalar<V>.Supported || !allowed || access?.Invoke(member).CanCopy == false)
            {
                Columns.Remove(member.Id);
                return false;
            }
            if (first) Columns[member.Id] = Parse<V>;
            return indexes.TryGetValue(member.Id, out index) && Columns.ContainsKey(member.Id);
        }

        public void Field<V>(EditMember member, EditField<V> field, bool nullable)
        {
            if (Accept<V>(member, out int index)) values[index] = field.Value;
        }

        public void Display<V>(EditMember member, Func<V> read)
        {
            if (!Accept<V>(member, out int index)) return;
            try { values[index] = read(); }
            catch (ArgumentException) { Columns.Remove(member.Id); }
        }

        public void Group(EditMember member, IEditFields fields)
        {
            bool previous = allowed;
            allowed = allowed && access?.Invoke(member).CanCopy != false;
            fields.Visit(this);
            allowed = previous;
        }

        // Nested repeats have their own row identities and queries.
        public void Table<K, T, F>(EditMember member, EditRows<K, T, F> rows, bool scalarRows)
            where K : notnull where F : IEditFields { }
    }
}
