using System.Globalization;

namespace Immutive.StructuralView.Editing;

/// <summary>A view is a query over one session table. It never reorders the draft.</summary>
public abstract partial class EditRowView
{
    private protected EditRowView() { }
    internal abstract (Draft Draft, string Address) Source { get; }
    internal abstract IEditFields? FirstRow();
    internal abstract IEnumerable<(object Key, string? Group)> Order(
        Func<EditMember, EditAccess>? access, Func<object, bool>? include);

    /// <summary>Project the permitted rows, retaining a representative key for each collapsed group.
    /// Returns null for another table. Pass the table's inherited access policy and row visibility on every refresh.
    /// Header queries require copy access in every included row. Culture governs string ordering and new filter inputs.</summary>
    public IReadOnlyList<(K Key, string? Group)>? Project<K, V, F>(EditRows<K, V, F> table,
        Func<EditMember, EditAccess>? access = null, Func<K, bool>? include = null, CultureInfo? culture = null)
        where K : notnull
    {
        ArgumentNullException.ThrowIfNull(table);
        if (Source != table.Source) return null;
        this.culture = culture ?? CultureInfo.CurrentCulture;
        return Order(access, include == null ? null : key => include((K)key)).Select(r => ((K)r.Key, r.Group)).ToArray();
    }
}

/// <summary>Call Rows after a change to read the full result, independent of paging.</summary>
public sealed class EditRowView<K, F> : EditRowView where K : notnull
{
    private readonly Func<(Draft, string)> source;
    private readonly Func<IEnumerable<(K Key, F Fields, string? Group)>> query;

    internal EditRowView(Func<(Draft, string)> source, Func<IEnumerable<(K, F, string?)>> query)
        => (this.source, this.query) = (source, query);

    internal override (Draft Draft, string Address) Source => source();
    internal override IEditFields? FirstRow() => query().FirstOrDefault().Fields as IEditFields;

    internal override IEnumerable<(object Key, string? Group)> Order(
        Func<EditMember, EditAccess>? access, Func<object, bool>? include) =>
        Evaluate(include == null ? query() : query().Where(r => include(r.Key)), access, project: true)
            .Select(row => ((object)row.Key, row.Group));

    /// <summary>Capture all matches including collapsed groups, before UI-specific visibility and paging.
    /// Use the host query for application permissions. Fields remain live until removed or saved.</summary>
    public IReadOnlyList<(K Key, F Fields, string? Group)> Rows() =>
        (HasQuery ? Evaluate(query(), null, project: false) : query()).ToArray();
}
