using System.Globalization;
using Immutive.StructuralView.Inputs;

namespace Immutive.StructuralView.Editing;

public abstract partial class EditRowView
{
    private readonly List<(string Id, bool Descending)> sorts = [];
    private readonly List<string> groups = [];
    private sealed record Condition(string Text, Predicate<object?> Matches, CultureInfo Culture,
        IReadOnlyList<string?>? Values = null);
    private readonly Dictionary<string, Condition> filters = [];
    private sealed record TextSearch(string Text, Dictionary<string, Predicate<object?>> Terms);
    private TextSearch? search;
    private readonly HashSet<GroupPath> collapsed = [];
    private readonly Dictionary<object, (string Label, int Count, bool Collapsed, object Id)[]> headings = [];
    private CultureInfo culture = CultureInfo.CurrentCulture;
    private Dictionary<string, ColumnHandlers>? columns;
    private bool HasFilter => search != null || filters.Count != 0;
    internal bool ProjectsAll => StorageOrder && !HasFilter && collapsed.Count == 0;
    private protected bool HasQuery => HasFilter || sorts.Count + groups.Count != 0;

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

    /// <summary>Return the accepted condition, or an empty string for a multiple selection or no filter. Check FilterValues for a multiple selection.</summary>
    public string FilterText(string id) => filters.GetValueOrDefault(id)?.Text ?? "";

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
            if (!CanQuery(id) || columns![id].Parse(expression, culture) is not { } predicate) return false;
            filters[id] = new(expression, predicate, culture);
        }
        Notify();
        return true;
    }

    /// <summary>The accepted search text, or an empty string when no search is active.</summary>
    public string SearchText => search?.Text ?? "";

    /// <summary>Match a literal substring in any specified string column, ignoring case in the input culture.
    /// Column filters still apply. Empty input clears only the search. Invalid columns or a missing scope
    /// return false without replacing the search. Losing copy access to any search column clears the search on projection.</summary>
    public bool Search(string? text, params string[] ids)
    {
        if (string.IsNullOrEmpty(text))
        {
            if (search == null) return true;
            search = null;
        }
        else
        {
            if (ids is not { Length: > 0 }) return false;
            var terms = new Dictionary<string, Predicate<object?>>();
            string expression = "~" + text;
            foreach (var id in ids)
            {
                if (id == null || !CanQuery(id) || columns![id].Parse(expression, culture) is not { } matches)
                    return false;
                terms[id] = matches;
            }
            search = new(text, terms);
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

    /// <summary>Clear the search, header filters, sorting, grouping and collapse state. The host's base query remains in effect.</summary>
    public void Clear()
    {
        if (!HasQuery) return;
        ResetQuery();
        Notify();
    }

    private protected void ResetQuery()
    {
        search = null;
        filters.Clear();
        sorts.Clear();
        groups.Clear();
        collapsed.Clear();
    }

    internal IReadOnlyList<(string Label, int Count, bool Collapsed, object Id)> Groups(object key) =>
        headings.GetValueOrDefault(key) ?? [];

    internal string? HostGroup(object key) =>
        Groups(key) is [{ Id: GroupPath path }, ..] ? path.Parent?.Value as string : null;

    private void Notify()
    {
        if (restoringHeaders) return;
        headings.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // One request per render. Never keep values from a previous permission scope.
    internal sealed class ValueChoices(string id, string search)
    {
        internal string Id => id;
        internal string Search => search;
        internal List<(string Expression, string Label, object? Value)> Options { get; } = [];
        internal bool TooMany { get; set; }
        internal bool HasUnselectableValues { get; set; }
    }

    // Paths use typed values, including null. Labels are not unique and may change with culture.
    // 表示名は重複し、カルチャでも変わる。折り畳みの識別には親と型付きの値を使う。
    private sealed record GroupPath(GroupPath? Parent, string? Field, object? Value);

    private protected IEnumerable<(K Key, F Fields, string? Group)> Evaluate<K, F>(
        IEnumerable<(K Key, F Fields, string? Group)> source, Func<EditMember, EditAccess>? access, bool project,
        ValueChoices? choices = null)
        where K : notnull
    {
        // Visit once per row, reading only the active keys. A denied cell disables that
        // column for the entire projection, before it can affect membership, order or counts.
        if (project) headings.Clear();
        if (!HasQuery && choices == null)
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

        // Keep the live fields in one array. Sort and group integer offsets, with
        // one value vector per active column even when it serves several operations.
        // 行は一度だけ保持し、条件・順序・グループで同じ列の値を共有する。
        var data = source.ToArray();
        var keys = filters.Keys.Concat(sorts.Select(s => s.Id)).Concat(groups);
        if (search != null) keys = keys.Concat(search.Terms.Keys);
        var values = keys.Distinct().ToDictionary(id => id, _ => new object?[data.Length]);
        if (choices != null && !values.ContainsKey(choices.Id)) values.Add(choices.Id, new object?[data.Length]);
        var reader = new ColumnReader(access, values);
        foreach (var row in data) reader.Read(row.Fields as IEditFields);
        if (project) columns = reader.Columns;
        if (data.Length == 0) yield break;
        if (reader.Columns.Count == 0 || values.Keys.Any(id => !reader.Columns.ContainsKey(id)))
        {
            // A computed value may become unavailable between projections. Do not
            // treat a failed getter as an actual null for sorting or filtering.
            foreach (var id in values.Keys)
                if (!reader.Columns.ContainsKey(id))
                {
                    columns?.Remove(id);
                    filters.Remove(id);
                }
            sorts.RemoveAll(s => !reader.Columns.ContainsKey(s.Id));
            if (groups.RemoveAll(id => !reader.Columns.ContainsKey(id)) > 0) collapsed.Clear();
            if (search != null && search.Terms.Keys.Any(id => !reader.Columns.ContainsKey(id))) search = null;
            headings.Clear();
        }
        var result = Enumerable.Range(0, data.Length);
        if (search != null)
        {
            var terms = search.Terms.Select(t => (Column: values[t.Key], Matches: t.Value)).ToArray();
            result = result.Where(i =>
            {
                foreach (var (column, matches) in terms)
                    if (matches(column[i])) return true;
                return false;
            });
            // Choices and rows share the same matches, even for a column in the search scope.
            if (choices != null) result = result.ToArray();
        }
        // Count after visibility and copy checks, before grouping, collapsing or paging.
        // Replacing a filter must also offer alternatives hidden by that very filter.
        if (choices != null && reader.Columns.TryGetValue(choices.Id, out var handlers))
            CollectChoices(choices, values, handlers.Parse, result);
        foreach (var (id, filter) in filters)
        {
            var column = values[id];
            result = result.Where(i => filter.Matches(column[i]));
        }

        var ordered = SortOffsets(result, values);
        result = ordered ?? result;
        if (groups.Count == 0)
        {
            if (ordered != null && data.Any(r => r.Group != null))
                result = result.GroupBy(i => data[i].Group).SelectMany(g => g);
            foreach (int i in result) yield return data[i];
            yield break;
        }

        var path = new (string Label, int Count, bool Collapsed, object Id)[groups.Count];
        if (!data.Any(r => r.Group != null))
        {
            foreach (var row in Group(result, 0, new(null, null, null), null)) yield return row;
            yield break;
        }
        foreach (var outer in result.GroupBy(i => data[i].Group))
            foreach (var row in Group(outer, 0, new(null, null, outer.Key), outer.Key))
                yield return row;

        IEnumerable<(K Key, F Fields, string? Group)> Group(
            IEnumerable<int> rows,
            int depth, GroupPath parent, string? caption)
        {
            string field = groups[depth];
            var column = values[field];
            foreach (var bucket in rows.GroupBy(i => column[i]))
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
                    foreach (int i in bucket)
                    {
                        var item = data[i];
                        if (project) headings[item.Key] = levels;
                        yield return (item.Key, item.Fields, title);
                        if (closed) break;
                    }
                }
            }
        }
    }

    private IOrderedEnumerable<int>? SortOffsets(IEnumerable<int> result, Dictionary<string, object?[]> values)
    {
        IOrderedEnumerable<int>? ordered = null;
        var comparer = Comparer<object?>.Create((a, b) => Compare(a, b, culture));
        foreach (var (id, descending) in sorts)
        {
            var column = values[id];
            ordered = ordered == null
                ? descending ? result.OrderByDescending(i => column[i], comparer) : result.OrderBy(i => column[i], comparer)
                : descending ? ordered.ThenByDescending(i => column[i], comparer) : ordered.ThenBy(i => column[i], comparer);
        }
        return ordered;
    }

    // A plain sort cannot change the page count. Recheck every identity and
    // read the live keys once, but keep only the requested ranks. In particular,
    // never reverse equal keys or carry values into another permission scope.
    internal bool CanPageSort => StorageOrder && sorts.Count > 0 && groups.Count == 0 && !HasFilter;

    internal IEnumerable<(K Key, int Position)> SortedPage<K, V, F>(EditRows<K, V, F> table, int start, int size)
        where K : notnull where F : IEditFields
    {
        headings.Clear();
        var keys = new K[table.Count];
        var values = sorts.ToDictionary(s => s.Id, _ => new object?[keys.Length]);
        var reader = new ColumnReader(null, values);
        int index = 0;
        foreach (var (key, fields) in table.ViewRows())
        {
            keys[index++] = key;
            reader.Read(fields);
        }
        columns = reader.Columns;
        // A failed computed getter removes that term, just as in a full projection.
        sorts.RemoveAll(s => !columns.ContainsKey(s.Id));
        var offsets = Enumerable.Range(0, keys.Length);
        var order = SortOffsets(offsets, values) ?? offsets;
        foreach (int i in order.Skip(start).Take(size)) yield return (keys[i], i + 1);
    }

    private void CollectChoices(ValueChoices choices, Dictionary<string, object?[]> values, ParseCondition parse,
        IEnumerable<int> rows)
    {
        var others = filters.Where(f => f.Key != choices.Id).ToArray();
        var column = values[choices.Id];
        var counts = new SortedDictionary<int, int>(
            Comparer<int>.Create((a, b) => Compare(column[a], column[b], culture)));
        bool Eligible(int i)
        {
            foreach (var (id, filter) in others)
                if (!filter.Matches(values[id][i])) return false;
            return true;
        }
        bool searching = choices.Search.Length != 0;
        foreach (int i in rows)
        {
            if (!Eligible(i)) continue;
            if (!searching) counts[i] = counts.GetValueOrDefault(i) + 1;
            else if (culture.CompareInfo.IndexOf(ChoiceLabel(column[i]), choices.Search, CompareOptions.IgnoreCase) >= 0)
                counts.TryAdd(i, 0);
            if (counts.Count > ChoiceLimit) { choices.TooMany = true; return; }
        }
        // Different labels can select the same typed value (10 and 10.00).
        // Count every eligible match of the chosen values, keeping only the bounded set of labels.
        if (searching && counts.Count != 0)
            foreach (int i in rows)
                if (counts.TryGetValue(i, out int count) && Eligible(i)) counts[i] = count + 1;
        foreach (var (i, count) in counts)
        {
            var value = column[i];
            string label = ChoiceLabel(value);
            string expression = value == null ? "null" : "=" + (value as string ?? label);
            // Only offer values the existing filter understands without losing precision.
            if (parse(expression, culture)?.Invoke(value) != true)
            {
                choices.HasUnselectableValues = true;
                continue;
            }
            choices.Options.Add((expression, $"{label} ({count})", value));
        }

        string ChoiceLabel(object? value) => value switch
        {
            null => "null",
            string text => "\"" + text.Replace("\"", "\"\"") + "\"",
            _ => Scalar<object?>.Format(value, culture)
        };
    }

    private static int Compare(object? a, object? b, CultureInfo culture) =>
        a is string left && b is string right ? culture.CompareInfo.Compare(left, right) :
        Comparer<object?>.Default.Compare(a, b);

    private delegate Predicate<object?>? ParseCondition(string text, CultureInfo culture);

    private readonly record struct ColumnHandlers(ParseCondition Parse,
        Func<string, CultureInfo, (bool Success, object? Value)> Read);

    private static (bool, object?) ReadValue<V>(string text, CultureInfo culture)
    {
        var (ok, value) = Scalar<V>.Parse(text, culture);
        return (ok, value);
    }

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
    private sealed class ColumnReader(Func<EditMember, EditAccess>? access, Dictionary<string, object?[]> values) : IEditVisitor
    {
        internal Dictionary<string, ColumnHandlers> Columns { get; } = [];
        private int row;
        internal void Read(IEditFields? fields)
        {
            fields?.Visit(this);
            row++;
        }

        private bool allowed = true;
        private object?[]? Column<V>(EditMember member)
        {
            if (!Scalar<V>.Supported || !allowed || access?.Invoke(member).CanCopy == false)
            {
                Columns.Remove(member.Id);
                return null;
            }
            if (row == 0) Columns[member.Id] = new(Parse<V>, ReadValue<V>);
            return values.TryGetValue(member.Id, out var column) && Columns.ContainsKey(member.Id) ? column : null;
        }

        public void Field<V>(EditMember member, EditField<V> field, bool nullable)
        {
            if (Column<V>(member) is { } column) column[row] = field.Value;
        }

        public void Display<V>(EditMember member, Func<V> read)
        {
            if (Column<V>(member) is not { } column) return;
            try { column[row] = read(); }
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
