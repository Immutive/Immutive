using Immutive.StructuralView.Inputs;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using Immutive.StructuralView.Editing;

namespace Immutive.StructuralView.Blazor;

internal sealed record Item(EditMember Member, string Label, string Tab, string Panel, string? Table,
    string? Row, string Path, FieldStyle Style, EditorInput? Input, string? Display,
    string? Before, string? After, bool Changed, bool Nullable, bool Unset, Action? Clear, Action? Undo,
    Type? Kind, string? Error)
{
    internal string? TableAddress { get; init; }
    internal object? RowKey { get; init; }
    internal object? DetailState { get; init; }
    internal Item[]? Children { get; init; }
    internal bool IsTable { get; init; }
    internal string? StorageLabel { get; init; }
    internal Func<string?>? Supplement { get; init; }
    internal bool Converted => StorageLabel != null;
    internal string? OriginalText => Converted ? $"{StorageLabel} {Before}" : Before;
    internal EditAccess Access { get; init; }
    internal string? ParentAddress { get; init; }
    internal Band[] Bands { get; init; } = [];
    internal bool Invalid => Children?.Any(i => i.Invalid) == true || Input?.Invalid == true || Error != null;
    internal bool Pending => Changed || Invalid;
}

internal sealed record RowReview(string Path, string Kind, string Label, string Before, string After);
internal sealed record ChoiceRequest(EditRowView View, string Id, string Search = "",
    EditRowView.ValueSet? Selection = null);

internal sealed class Projection<T, F> : IEditVisitor where T : class where F : IEditFields
{
    private readonly EditorLayout<T> layout;
    private readonly EditSession<T, F> session;
    private readonly CultureInfo language;
    private readonly CultureInfo culture;
    private readonly Dictionary<string, FieldStyle> styles = new();
    private readonly Dictionary<string, ElementReference> elements;
    private readonly string prefix;
    private string group = "";
    private Band[] bands = [];
    private Band[] ancestors = [];
    private string? tableLabel;
    private EditMember? detail;
    private string? table;
    private string? row, tableAddress;
    private object? rowKey;
    private string trail = "";
    private Func<EditAccess> parent = () => new(EditMode.Editable);
    internal IReadOnlyList<EditProblem> Problems { get; }
    internal EditorIssues Issues { get; }
    internal Dictionary<string, int>? ListIssues { get; private set; }
    private readonly EditorText text;
    private readonly Func<EditProblem, string>? translate;
    private string? Error(EditMember m) =>
        EditorIssues.Describe(Issues.AtVisibleField(m.Address), language, translate: translate) ?? layout.Error?.Invoke(m);
    private readonly string? selected;
    private readonly TablePages pages;
    private readonly bool changesOnly, allRows;
    internal Dictionary<string, (TablePages.Page Page, HashSet<object> Keys)> Windows { get; } = new();
    internal Dictionary<string, Dictionary<object, (int Rank, string? Group)>> Orders { get; } = new();
    private readonly GridLayoutTarget? layoutTarget;
    private readonly ChoiceRequest? requested;
    internal EditRowView.ValueChoices? Choices { get; private set; }
    internal Dictionary<string, EditRowView> Queries { get; } = new();
    internal Dictionary<string, Band[]> RowHeaders { get; } = new();
    internal List<string> Tabs { get; } = [];
    private void Register(string name)
    {
        if (!Tabs.Contains(name)) Tabs.Add(name);
    }
    internal List<Item> Items { get; } = [];
    internal Dictionary<string, Item> Embedded { get; } = new();
    internal List<RowReview> Operations { get; } = [];
    internal bool CanCopyOperations { get; private set; } = true;
    internal bool Locked { get; private set; }
    internal string General => text.General;

    internal Projection(EditSession<T, F> session, EditorLayout<T> layout, string prefix,
        EditorText text, CultureInfo culture, Dictionary<string, ElementReference> elements,
        Func<EditProblem, string>? translate, string? selected, TablePages pages, bool changesOnly, bool allRows,
        ChoiceRequest? requested, GridLayoutTarget? layoutTarget = null)
    {
        this.layoutTarget = layoutTarget;
        this.selected = selected;
        this.requested = requested;
        this.pages = pages;
        this.allRows = allRows;
        this.changesOnly = changesOnly;
        this.elements = elements;
        Problems = session.Problems;
        Issues = new(Problems);
        this.text = text;
        language = text.Language;
        this.translate = translate;
        (this.layout, this.session, this.prefix, this.culture) =
            (layout, session, prefix, culture);
        foreach (var entry in layout.Styles) styles[session.FieldId(entry.Selection)] = entry.Style;
        session.Fields.Visit(this);
    }

    private EditAccess Access(EditMember m) => layout.Access?.Invoke(m) ?? new(EditMode.Editable);
    private string Name(EditMember m) => layout.Translate?.Invoke(m, m.Label(language)) ?? m.Label(language);
    private FieldStyle Style(EditMember m) => styles.GetValueOrDefault(m.Id) ?? new();
    private string Tab(FieldStyle style) => detail != null ? table! : style.Tab ?? (table != null ? table : General);
    private bool Grid => tableAddress != null && Queries.ContainsKey(tableAddress) && detail == null;
    private string Panel(FieldStyle style) => Grid ? "" : style.Group ?? (layout.Flatten ? "" : group);
    private Band[] Bands(FieldStyle style) => !Grid ? [] : style.Group switch
    {
        null => bands,
        "" => [],
        var label => [new("user:" + label, label)]
    };
    private static string Join(string left, string right) => left.Length == 0 ? right : left + " / " + right;

    public void Field<V>(EditMember m, EditField<V> field, bool nullable)
    {
        var ancestor = parent;
        EditAccess Policy() => ancestor().Restrict(Access(m)).Restrict(new(session.IsSaving ? EditMode.Disabled : EditMode.Editable));
        var policy = Policy();
        if (field.IsChanged && !policy.CanEdit) Locked = true;
        if (!policy.Visible) return;
        var style = Style(m);
        layoutTarget?.Record<V>(m.Id, tableAddress);
        var cell = layout.Conversions.Bind(field, m.Id, Policy, culture);
        bool converted = cell.Unit != null;
        string? storage = converted ? Name(m) : null;
        string label = style.Label ?? storage ?? Name(m);
        if (converted && style.Label == null) label += $" ({cell.Unit})";
        if (!cell.Access.CanEdit && field.IsChanged) Locked = true;
        string? error = Error(m);
        if (field.InvalidUnit is { } unit)
            error = text.Conversion(field.InputError, unit, error);
        var input = new EditorInput(new(elements, prefix + m.Address.Replace('/', '-'), label, cell, error));
        void Clear() { if (nullable && cell.Access.CanEdit) field.Set(default!); }
        void Undo() { if (cell.Access.CanEdit) field.Revert(); }
        string Exact(V value) => value is null ? "null" :
            value is string { Length: 0 } ? "\"\"" : Scalar<V>.Format(value, culture);
        string? Supplement() => cell.Access is { CanEdit: true, CanCopy: true } && field.TryGetInputValue(out var value)
            ? style.Supplement!(value) : null;
        Register(Tab(style));
        // Review and exports contain storage values, even when an editor has a custom unit label.
        Items.Add(new(m, label, Tab(style), Panel(style), table, row, Join(trail, storage ?? label), style, input, null,
            Exact(field.OriginalValue), Exact(field.Value), field.IsChanged, nullable,
            nullable && field.Value is null && field.InvalidText == null, Clear, Undo, converted ? typeof(object) : Scalar<V>.Type, error) { StorageLabel = storage, DetailState = detail == null ? null : (field.Value, field.InvalidText),
                TableAddress = tableAddress, RowKey = rowKey, ParentAddress = detail?.Address, Bands = Bands(style),
                Supplement = style.Supplement == null || style.Template != null ? null : Supplement });
    }

    public void Display<V>(EditMember m, Func<V> read)
    {
        var access = parent().Restrict(Access(m)).Restrict(new(EditMode.ReadOnly));
        if (!access.Visible) return;
        var style = Style(m);
        var label = style.Label ?? Name(m);
        string text;
        try
        {
            text = Scalar<V>.Format(read(), culture);
            layoutTarget?.Record<V>(m.Id, tableAddress);
        }
        catch (ArgumentException)
        {
            text = "—";
            layoutTarget?.Record<V>(m.Id, tableAddress, failed: true);
        }
        Register(Tab(style));
        Items.Add(new(m, label, Tab(style), Panel(style), table, row, Join(trail, label), style,
            null, text, null, null, false, false, false, null, null, null, Error(m)) { Access = access, TableAddress = tableAddress, RowKey = rowKey, ParentAddress = detail?.Address, Bands = Bands(style) });
    }

    public void Group(EditMember m, IEditFields fields)
    {
        var column = table == null ? null : layout.GroupColumns.FirstOrDefault(c => c.Id == m.Id);
        var previous = (group, trail, parent, bands);
        var start = Items.Count;
        if (column != null)
        {
            if (detail != null) throw new NotSupportedException("Nested group columns are not supported.");
            detail = m;
        }
        var ancestor = parent;
        parent = () => ancestor().Restrict(Access(m));
        group = Join(group, Name(m));
        trail = Join(trail, Name(m));
        if (Grid && !layout.Flatten) bands = [.. bands, new(m.Id, Name(m))];
        fields.Visit(this);
        var access = column == null ? default : parent();
        (group, trail, parent, bands) = previous;
        if (column == null) return;
        detail = null;
        var children = Items.GetRange(start, Items.Count - start).OrderBy(x => x.Style.Order).ToArray();
        Items.RemoveRange(start, children.Length);
        if (!access.Visible || children.Length == 0) return;
        string label = Name(m);
        var summary = column.Format(id => children.FirstOrDefault(x => x.Member.Id == id)?.Input?.Binding.Cell);
        Items.Add(new(m, label, table!, Panel(new()), table, row, Join(trail, label), new(), null, summary,
            null, null, children.Any(x => x.Changed), false, false, null, null, null, null)
            { TableAddress = tableAddress, RowKey = rowKey, Children = children, Access = access, Bands = bands });
    }

    public void Table<K, V, R>(EditMember m, EditRows<K, V, R> rows, bool scalarRows)
        where K : notnull where R : IEditFields
    {
        if (detail != null) throw new NotSupportedException("A group column cannot contain another table.");
        // Without tabs, each repeated child occupies a cell of its parent. Its own
        // table address (including ancestor row handles) scopes paging and clipboard.
        var inline = table != null && !layout.Tabs;
        int start = Items.Count;
        var previous = (table, row, trail, parent, group, tableAddress, rowKey);
        var previousBands = (bands, ancestors, tableLabel);
        bands = [];
        if (tableAddress != null && row != null)
            ancestors = [.. ancestors, new(tableLabel!, row)];
        var ancestor = parent;
        Func<EditAccess> policy = () => ancestor().Restrict(Access(m));
        // Row headings also feed child labels, diagnostics, review and exports. Keep
        // the actual key for edits, but never echo a restricted value in a path.
        // 行見出しは子表・エラー・確認画面・出力でも使う。非公開キーは照合にだけ使う。
        bool MayLabel(K key) => rows.Positional ||
            rows.KeyMember(key) is { } member && policy().Restrict(Access(member)).CanCopy;
        if (rows.Positional && Issues.NeedsListCheck(m.Address) && policy().CanCopy)
            (ListIssues ??= new()).Add(m.Address, rows.Count);
        var name = Name(m);
        tableLabel = name;
        table = Join(trail, name);
        tableAddress = m.Address;
        group = "";
        // Keep the authorized row caption separate from the stored position on either side.
        string Position(int? index) => index is null ? text.NoRow : rows.Positional
            ? string.Format(language, text.ListIndex, index.Value)
            : string.Format(language, text.RowPosition, index.Value + 1);
        foreach (var delta in rows.Changes())
        {
            var access = policy();
            if (!access.CanEdit || layout.ShowRow?.Invoke(m, delta.Key.ToString()!) == false) Locked = true;
            else
            {
                var (kind, label) = delta.Operation switch
                {
                    RowOperation.Added => ("added", text.Added),
                    RowOperation.Removed => ("removed", text.Removed),
                    _ => ("moved", text.Moved)
                };
                CanCopyOperations &= access.CanCopy;
                var caption = MayLabel(delta.Key) ? rows.Caption(delta) : $"#{(delta.After ?? delta.Before) + 1}";
                Operations.Add(new($"{table} [{caption}]", kind, label, Position(delta.Before), Position(delta.After)));
            }
        }
        // A hidden flat table needs only the fields that contribute to counters and review.
        // Arbitrary policy or validation callbacks may depend on unedited siblings.
        bool simple = scalarRows && rows.Count > 0 && layout.Access == null &&
            layout.ShowRow == null && layout.Error == null && Problems.Count == 0 &&
            !styles.Values.Any(s => s.Tab != null);
        bool sparse = simple && layout.Tabs && (selected ?? Tabs.FirstOrDefault()) is { } active &&
            active != table;
        bool paged = simple && layout.PageSize > 0 && rows.Count > layout.PageSize &&
            !styles.Values.Any(s => s.Group != null);
        EditRowView? pageSort = null;
        // Keep all authorized changes in review even when they leave the query.
        // A plain paged table already has a storage order. Validate all keys but
        // avoid building rows just to reconstruct that order in a second index.
        foreach (var view in layout.RowViews)
        {
            if (!view.Prepare(rows, culture)) continue;
            Queries.Add(m.Address, view);
            if (layoutTarget?.View == view)
            {
                // A computed column may fail beyond the first page. Check its availability
                // before accepting a saved query and publishing the updated view.
                layoutTarget.Table = m;
                sparse = paged = false;
            }
            if (ancestors.Length > 0 && !layout.Flatten) RowHeaders.Add(m.Address, ancestors);
            EditRowView.ValueChoices? request = null;
            if (requested is { } choice && choice.View == view)
                Choices = request = new(choice.Id, choice.Search);
            if (request == null && simple && layout.PageSize > 0 && rows.Count > layout.PageSize &&
                view.TryStorageOrder(rows)) continue;
            // Pending review, reveal, policies and grouping need the full projection.
            if (paged && !sparse && !changesOnly && !allRows && pages.Reveal == null && request == null &&
                !session.HasPendingChanges && view.CanPageSort)
            {
                pageSort = view;
                continue;
            }
            var order = view.Order(
                layout.Access == null && layout.ShowRow == null ? null : field => policy().Restrict(Access(field)),
                layout.ShowRow == null ? null : key => policy().Visible && layout.ShowRow(m, key.ToString()!), request);
            var ranks = new Dictionary<object, (int Rank, string? Group)>(
                layout.ShowRow == null && view.ProjectsAll ? rows.Count : 0);
            foreach (var (key, label) in order) ranks.Add(key, (ranks.Count, label));
            Orders.Add(m.Address, ranks);
        }
        Dictionary<K, int>? positions = null;
        if (sparse || (simple && changesOnly && layout.PageSize > 0))
        {
            Register(table);
            foreach (var pending in rows.PendingRows()) VisitRow(pending.Key, pending.Fields);
        }
        else if (pageSort != null)
        {
            var page = pages.Get(m.Address, "", layout.Tabs ? table : "", false, layout.PageSize, rows.Count);
            var shown = new HashSet<object>();
            Windows[m.Address] = (page, shown);
            foreach (var (key, position) in pageSort.SortedPage(rows, page.Start, page.Size))
            {
                shown.Add(key);
                VisitRow(key, rows.ByKey(key), position);
            }
        }
        else if (paged)
        {
            // Preserve model order for review, and project pending rows exactly once.
            // 確認画面の順序を維持し、ページ外の変更・エラーも一度だけ集計する。
            var pending = rows.PendingRows().Select(x => x.Key).ToHashSet();
            var keys = rows.Keys();
            var ranks = allRows ? null : Orders.GetValueOrDefault(m.Address);
            int Rank(K key, int index) => ranks == null ? index :
                ranks.TryGetValue(key, out var match) ? match.Rank : -1;
            int reveal = -1;
            if (pages.Reveal is { } target && target.TableAddress == m.Address && target.RowKey is K wanted)
                for (int i = 0; i < keys.Count; i++)
                    if (EqualityComparer<K>.Default.Equals(keys[i], wanted)) { reveal = Rank(wanted, i); break; }
            var page = pages.Get(m.Address, "", layout.Tabs ? table : "", false, layout.PageSize,
                ranks?.Count ?? rows.Count, reveal);
            if (ranks?.Count == 0) Register(table);
            var shown = new HashSet<object>();
            Windows[m.Address] = (page, shown);
            for (int i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                int position = Rank(key, i);
                if (position >= page.Start && position - page.Start < page.Size) shown.Add(key);
                // Keep the headers available to clear a filter with no matches.
                else if (!pending.Contains(key) && !(i == 0 && ranks?.Count == 0)) continue;
                VisitRow(key, rows.ByKey(key), i + 1);
            }
        }
        else
        {
            int position = 0;
            foreach (var key in rows.Keys()) VisitRow(key, rows.ByKey(key), ++position);
        }
        (table, row, trail, parent, group, tableAddress, rowKey) = previous;
        (bands, ancestors, tableLabel) = previousBands;
        if (inline)
        {
            var fields = Items.GetRange(start, Items.Count - start).ToArray();
            Items.RemoveRange(start, fields.Length);
            var access = policy();
            if (!access.Visible || (fields.Length == 0 && rows.Count > 0 && !Windows.ContainsKey(m.Address))) return;
            var column = new Item(m, name, table!, Panel(new()), table, row, Join(trail, name), new(), null, null,
                null, null, fields.Any(x => x.Changed), false, false, null, null, null, null)
            {
                TableAddress = tableAddress, RowKey = rowKey, Children = fields, Access = access, IsTable = true, Bands = bands
            };
            Embedded.Add(m.Address, column);
            Items.Add(column);
        }

        void VisitRow(K key, R fields, int? position = null)
        {
            parent = () => layout.ShowRow?.Invoke(m, key.ToString()!) == false ? default : policy();
            if (MayLabel(key)) row = rows.Caption(key);
            else
            {
                if (position == null)
                {
                    positions ??= rows.Keys().Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i + 1);
                    position = positions[key];
                }
                row = $"#{position}";
            }
            rowKey = key;
            trail = $"{table} [{row}]";
            fields.Visit(this);
        }
    }
}
