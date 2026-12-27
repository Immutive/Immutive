using System.Collections;
using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView.Editing;

/// <summary>The ordered locations of one diagnostic. Row paths are expanded only when read.</summary>
public sealed class EditTargets : IReadOnlyList<StructurePath>
{
    internal abstract class Column(StructurePath table, string member)
    {
        internal readonly StructurePath Table = table;
        internal readonly string Member = member;
        internal abstract int Count { get; }
        internal abstract StructurePath Path(int index);
    }

    private sealed class Column<K>(StructurePath table, string member, K[] keys) : Column(table, member)
        where K : notnull
    {
        internal readonly K[] Keys = keys;
        internal override int Count => Keys.Length;
        internal override StructurePath Path(int index) => Table.AppendKey(Keys[index]).AppendMember(Member);
    }

    private readonly StructurePath? single;
    private readonly Column? column;
    private EditTargets(StructurePath? single, Column? column) => (this.single, this.column) = (single, column);

    /// <summary>Keep one location, including a group or collection when no individual cell is known.</summary>
    public static EditTargets At(StructurePath path) => new(path ?? throw new ArgumentNullException(nameof(path)), null);

    /// <summary>Snapshot the contributing keys in order for one column of a keyed table. An optional related field comes first.</summary>
    public static EditTargets Rows<TKey>(StructurePath table, IEnumerable<TKey> keys, string member,
        StructurePath? related = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrWhiteSpace(member);
        var copy = keys.ToArray();
        if (copy.Length == 0) throw new ArgumentException("Expected at least one row key.", nameof(keys));
        foreach (var key in copy) ArgumentNullException.ThrowIfNull(key);
        return new(related, new Column<TKey>(table, member, copy));
    }

    /// <summary>Number of targets, including the optional related field.</summary>
    public int Count => (single is null ? 0 : 1) + (column?.Count ?? 0);

    /// <summary>Expand a target to its full schema path.</summary>
    public StructurePath this[int index]
    {
        get
        {
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (single is not null && index-- == 0) return single;
            return column!.Path(index);
        }
    }

    /// <summary>Enumerate full schema paths in target order.</summary>
    public IEnumerator<StructurePath> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Bind to current generated fields. An unresolved location produces a restricted problem without its message.</summary>
    /// <remarks>Recompute the contributors inside ValidateWith. Keys identify current rows, not earlier incarnations of a deleted row.</remarks>
    public IReadOnlyList<EditProblem> Problems(IEditFields fields, string code, string message, bool warning = false)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentNullException.ThrowIfNull(message);
        var result = new EditProblem[Count];
        var resolver = new Resolver(result, code, message, warning);
        if (single is not null) resolver.Bind(fields, single, null);
        if (column is not null) resolver.Bind(fields, column.Table, column);
        if (result[^1] is null)
            return [new EditProblem("?", "", warning) { Code = code }];
        return result;
    }

    // The generated visitor supplies the local member ID at each level. Never parse
    // display text, assume a column number, or match a leaf in a different parent.
    internal sealed class Resolver(EditProblem[] problems, string code, string message, bool warning) : IEditVisitor
    {
        private StructurePath path = null!;
        private Column? column;
        // Only this visitor sees the token. The address comes from the bound field.
        private static readonly EditMember Target = new("", "", static _ => "");
        private EditMember? selected;
        private int step, count;

        internal EditMember? Match(Cursor cursor, int slot, string id)
        {
            if (selected != null || id != (step < path.Count ? path[step].MemberId : column?.Member)) return null;
            cursor.Find(); // Check the lifetime even when schema metadata is unnecessary.
            // The generator already matched the member on its exact schema. For
            // derived schemas recheck the placement, including removals via Without.
            return selected = cursor.Draft.GeneratedLayout ? Target : cursor.Describe(slot, id);
        }

        internal void Bind(IEditFields root, StructurePath location, Column? rows)
        {
            if (location.IsRoot) return;
            (path, column) = (location, rows);
            Visit(root, 0);
        }

        private void Visit(IEditFields fields, int position)
        {
            var parent = selected;
            int previous = step;
            step = position;
            selected = null;
            fields.Visit(this);
            selected = parent;
            step = previous;
        }

        public void Field<V>(EditMember member, EditField<V> field, bool nullable)
        {
            if (!ReferenceEquals(member, selected) || step != (column == null ? path.Count - 1 : path.Count)) return;
            problems[count++] = new(field.Address, message, warning) { Code = code };
        }

        public void Group(EditMember member, IEditFields fields)
        {
            if (ReferenceEquals(member, selected) && step + 1 < path.Count) Visit(fields, step + 1);
        }

        public void Table<K, T, F>(EditMember member, EditRows<K, T, F> rows, bool scalarRows)
            where K : notnull where F : IEditFields
        {
            if (!ReferenceEquals(member, selected) || rows.Positional) return;
            if (step + 1 == path.Count && column is Column<K> group)
            {
                foreach (var key in group.Keys)
                    if (rows.TryTarget(key, out var row)) Visit(row, path.Count);
            }
            else if (step + 2 < path.Count && path[step + 1].Inner is E.PathSegment.Key segment &&
                segment.Value is K parent && segment.Equals(E.PathSegment.Key.Create(parent)) &&
                rows.TryTarget(parent, out var ancestor))
                Visit(ancestor, step + 2);
        }

        public void Display<V>(EditMember member, Func<V> read) { }
    }
}
