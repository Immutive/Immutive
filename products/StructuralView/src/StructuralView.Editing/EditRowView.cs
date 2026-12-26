using System.Globalization;

namespace Immutive.StructuralView.Editing;

/// <summary>A view is a query over one session table. It never reorders the draft.</summary>
public abstract partial class EditRowView
{
    private protected EditRowView() { }
    internal abstract (Draft Draft, string Address) Source { get; }
    internal abstract IEditFields? FirstRow();
    internal abstract IEnumerable<(object Key, string? Group)> Order(
        Func<EditMember, EditAccess>? access, Func<object, bool>? include, ValueChoices? choices);

    /// <summary>Project the permitted rows, retaining a representative key for each collapsed group.
    /// Returns null for another table. Pass the table's inherited access policy and row visibility on every refresh.
    /// Header queries require copy access in every included row. Culture governs string ordering and new filter inputs.</summary>
    public IReadOnlyList<(K Key, string? Group)>? Project<K, V, F>(EditRows<K, V, F> table,
        Func<EditMember, EditAccess>? access = null, Func<K, bool>? include = null, CultureInfo? culture = null)
        where K : notnull
    {
        if (!Prepare(table, culture)) return null;
        return Order(access, include == null ? null : key => include((K)key), null)
            .Select(r => ((K)r.Key, r.Group)).ToArray();
    }

    internal bool Prepare<K, V, F>(EditRows<K, V, F> table, CultureInfo? culture) where K : notnull
    {
        ArgumentNullException.ThrowIfNull(table);
        // Editors try each configured view against every table. A deleted parent
        // leaves no matching child table, but undo may bring it back. Keep host
        // callbacks and the actual row query outside this exception boundary.
        try { if (Source != table.Source) return false; }
        catch (Exception e) when (e is StaleEditException or MissingRowException) { return false; }
        this.culture = culture ?? CultureInfo.CurrentCulture;
        return true;
    }

    internal bool StorageOrder { get; init; }

    // Only for an unrestricted table whose view has neither host nor header operations.
    internal bool TryStorageOrder<K, V, F>(EditRows<K, V, F> table) where K : notnull
    {
        if (!StorageOrder || HasQuery) return false;
        headings.Clear();
        var reader = new ColumnReader(null, []);
        foreach (var row in table.ViewRows(headersOnly: true)) reader.Read(row.Fields as IEditFields);
        columns = reader.Columns;
        return true;
    }
}

/// <summary>Call Rows after a change to read the full result, independent of paging.</summary>
public sealed class EditRowView<K, F> : EditRowView where K : notnull
{
    private readonly Func<(Draft, string)> source;
    internal delegate IEnumerable<(K Key, F Fields, string? Group)> RowQuery(
        IEnumerable<(K Key, F Fields)>? boundRows = null);

    private readonly RowQuery query;

    internal EditRowView(Func<(Draft, string)> source, RowQuery query)
        => (this.source, this.query) = (source, query);

    // Bind the actual table once per refresh. Rebinding every projected key scans all
    // additions for each visible row. Finish checking permissions before displaying any cell.
    // 表示行ごとに追加行を再検索しない。権限の検査を終え、今回の表の行だけを表示する。
    internal (K Key, F Fields, string? Group)[]? ProjectFields<V>(EditRows<K, V, F> table,
        Func<EditMember, EditAccess>? access, CultureInfo culture) =>
        Prepare(table, culture) ? Evaluate(query(table.ViewRows()), access, project: true).ToArray() : null;

    internal override (Draft Draft, string Address) Source => source();
    internal override IEditFields? FirstRow() => query().FirstOrDefault().Fields as IEditFields;

    internal override IEnumerable<(object Key, string? Group)> Order(
        Func<EditMember, EditAccess>? access, Func<object, bool>? include, ValueChoices? choices) =>
        Evaluate(include == null ? query() : Included(include), access, project: true, choices)
            .Select(row => ((object)row.Key, row.Group));

    private IEnumerable<(K Key, F Fields, string? Group)> Included(Func<object, bool> include)
    {
        bool skipped = false, visible = false;
        foreach (var row in query())
        {
            if (!include(row.Key)) { skipped = true; continue; }
            visible = true;
            yield return row;
        }
        // Only revocation of every row invalidates the query. An empty host result can recover.
        // 全行の閲覧権限を失った場合に限り条件を破棄する。元の一覧が空でも条件は残す。
        if (skipped && !visible) ResetQuery();
    }

    /// <summary>Capture all matches including collapsed groups, before UI-specific visibility and paging.
    /// Use the host query for application permissions. Fields remain live until removed or saved.</summary>
    public IReadOnlyList<(K Key, F Fields, string? Group)> Rows() =>
        (HasQuery ? Evaluate(query(), null, project: false) : query()).ToArray();
}
