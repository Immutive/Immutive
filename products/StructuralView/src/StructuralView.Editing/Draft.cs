namespace Immutive.StructuralView.Editing;

internal sealed class StaleEditException(string message) : InvalidOperationException(message);

internal interface ISequence
{
    ISequence Copy();
}

// Only edited paths own nodes. A batch copies just the sparse draft, never the model.
internal sealed class Node
{
    internal Dictionary<int, object?>? Values;
    internal Dictionary<int, InvalidInput>? Invalid;
    internal Dictionary<int, Node>? Children;
    internal ISequence? Sequence;
    internal bool Empty => Values is not { Count: > 0 } && Invalid is not { Count: > 0 }
        && Children is not { Count: > 0 } && Sequence is null;
    internal bool Changed => Sequence != null || Values is { Count: > 0 } ||
        Children?.Values.Any(child => child.Changed) == true;
    internal bool HasErrors => Invalid is { Count: > 0 } || Children?.Values.Any(child => child.HasErrors) == true;
    internal Node Copy() => new()
    {
        Values = Values is null ? null : new(Values),
        Invalid = Invalid is null ? null : new(Invalid),
        Sequence = Sequence?.Copy(),
        Children = Children?.ToDictionary(p => p.Key, p => p.Value.Copy())
    };
}

internal sealed class Draft(DefinitionContext context, Action notify)
{
    internal DefinitionContext Context => context;
    internal Node? Root;
    // Only schema placements, never row keys, addresses or permissions.
    internal List<Cursor.Placement>? Targets;
    internal bool Expired;
    internal bool Saving;
    internal bool Batching;
    internal bool BatchEdited;
    internal bool BatchNotify;
    internal long Revision;
    internal int NextId;

    internal void Check(bool write = false)
    {
        if (Expired) throw new StaleEditException("The edit belongs to a previous snapshot.");
        if (write && Saving) throw new InvalidOperationException("Saving is in progress.");
    }

    internal void Publish()
    {
        Revision++;
        if (Batching) BatchEdited = true;
        else notify();
    }
}

internal sealed class Cursor(Draft draft, DefinitionPath path, Cursor? parent = null, int index = 0, Action<int, ISequence?>? check = null)
{
    internal Draft Draft => draft;
    // This cursor's prefix uses its immutable slot or draft row ID. Never share
    // it with sibling rows, even when they have the same caption.
    private string? prefix;
    internal string Address(int slot) => parent is null ? slot.ToString(System.Globalization.CultureInfo.InvariantCulture)
        : (prefix ??= parent.Address(index)) + "/" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
    // Row cursors share a definition path. Only column metadata belongs on the table.
    // 列定義は表内で共通。行のアドレスと表示言語は利用時に解決する。
    private sealed record ColumnInfo(string Id, Func<System.Globalization.CultureInfo, string> Label);
    private Dictionary<string, ColumnInfo?>? columns;

    internal EditMember? Describe(int slot, string id)
    {
        draft.Check();
        var column = parent != null && ReferenceEquals(parent.Path, path) ? parent.Column(id) : Resolve(id);
        return column is { } c ? new(c.Id, Address(slot), c.Label) : null;
    }

    internal sealed record Placement(string?[] Steps, string Name, string Id, Func<System.Globalization.CultureInfo, string> Label);

    // All rows share the same placement. Resolve it once per draft, including
    // exclusions from Without, but always check the lifetime and bind the current address.
    internal EditMember? DescribeTarget(int slot, string id)
    {
        Find();
        var targets = draft.Targets ??= [];
        foreach (var known in targets)
            if (known.Name == id && path.Steps.AsSpan().SequenceEqual(known.Steps))
                return new(known.Id, Address(slot), known.Label);
        if (Resolve(id) is not { } column) return null;
        targets.Add(new(path.Steps, id, column.Id, column.Label));
        return new(column.Id, Address(slot), column.Label);
    }

    private DefinitionPath Path => path;

    private ColumnInfo? Column(string id)
    {
        columns ??= new();
        if (!columns.TryGetValue(id, out var column)) columns.Add(id, column = Resolve(id));
        return column;
    }

    // A scalar element is the field itself. The generated editor uses an empty
    // member name here, which is never a valid declared member ID.
    private DefinitionPath FieldPath(string id) =>
        id.Length == 0 && path.Steps is [.., null] ? path : new([.. path.Steps, id]);

    internal void RequireValueList<K, V>(string id)
    {
        var list = new DefinitionPath([.. path.Steps, id]);
        var repetition = draft.Context.Find(list).Repetition;
        if (typeof(K) != typeof(int) || repetition?.Kind != Engine.GroupKind.Sequence ||
            repetition.ElementType != typeof(V) || draft.Context.Find(list.Element()).Kind != Engine.FieldKind.Scalar)
            throw new ArgumentException("A positional binding requires an unkeyed scalar list and integer row IDs.", nameof(id));
    }

    private ColumnInfo? Resolve(string id)
    {
        try
        {
            var field = draft.Context.Find(FieldPath(id));
            return new(field.Reference.FieldId.Value, culture => field.GetDisplayName(new(culture, culture)));
        }
        catch (ArgumentException) { return null; } // Without removed this placement.
    }

    internal Cursor Member(int slot, string id, bool repeated = false)
    {
        DefinitionPath child = new([.. path.Steps, id]);
        return new(draft, repeated ? child.Element() : child, this, slot);
    }
    internal DefinitionPath CheckField(string id)
    {
        draft.Check(true);
        var field = FieldPath(id);
        draft.Context.Find(field);
        return field;
    }

    internal Cursor Child(int id, Action<int, ISequence?>? guard = null) => new(draft, path, this, id, guard);
    internal int NewId() => checked(--draft.NextId);
    internal Node? Find()
    {
        if (parent is null)
        {
            draft.Check();
            return draft.Root;
        }
        // Give each row guard its table delta on the way back down. Looking up
        // that table again inside each guard doubles the work at every level.
        var node = parent.Find();
        check?.Invoke(index, node?.Sequence);
        return node?.Children?.GetValueOrDefault(index);
    }

    internal Node Ensure()
    {
        draft.Check(true);
        // Validate the entire path before creating any missing draft nodes.
        return Find() ?? CreatePath();
    }

    private Node CreatePath()
    {
        if (parent is null) return draft.Root ??= new();
        var children = parent.CreatePath().Children ??= new();
        if (!children.TryGetValue(index, out var node)) children.Add(index, node = new());
        return node;
    }

    internal bool Revert()
    {
        draft.Check(true);
        if (Find() is null) return false;
        if (parent is null) draft.Root = null;
        else
        {
            parent.Find()!.Children!.Remove(index);
            parent.Prune();
        }
        return true;
    }

    internal void Prune()
    {
        if (Find() is { Empty: true }) Revert();
    }
}
