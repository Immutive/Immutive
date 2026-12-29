using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

// Only the two keyed schemas in this experiment are supported. A session's
// opaque addresses are resolved afresh. Never parse their spelling as a key.
internal sealed class Locations : IEditVisitor
{
    internal sealed record Cell(StructurePath Path, EditField<int> Field);
    private readonly Dictionary<string, Cell> lookup = new(StringComparer.Ordinal);
    private StructurePath parent = StructurePath.Root;
    internal IEnumerable<Cell> Integers => lookup.Values;

    private readonly IReadOnlyDictionary<string,StructureFieldInfo> description;
    internal Locations(IEditFields fields, IEnumerable<StructureFieldInfo> metadata)
    {
        description = metadata.ToDictionary(item => item.Id);
        fields.Visit(this);
    }

    // EditMember.Id identifies a placement, not the model member within it.
    private string Member(EditMember member) => description[member.Id].MemberId
        ?? throw new NotSupportedException("No member at this placement");

    public void Field<V>(EditMember member, EditField<V> field, bool nullable)
    {
        if (field is EditField<int> integer)
            lookup.Add(member.Address, new(parent.AppendMember(Member(member)), integer));
    }

    public void Display<V>(EditMember member, Func<V> read) { }

    public void Group(EditMember member, IEditFields fields)
    {
        var previous = parent;
        parent = parent.AppendMember(Member(member));
        fields.Visit(this);
        parent = previous;
    }

    public void Table<K,T,F>(EditMember member, EditRows<K,T,F> rows, bool scalarRows)
        where K : notnull where F : IEditFields
    {
        if (typeof(K) != typeof(int) || description[member.Id] is not
            { Repetition: StructureRepeatKind.KeyedSequence, KeyType: { } type } || type != typeof(K))
            throw new NotSupportedException("Expected a single declared integer row key");
        var previous = parent;
        var table = parent.AppendMember(Member(member));
        foreach (var key in rows.Keys())
        {
            parent = table.AppendKey(key);
            rows.ByKey(key).Visit(this);
        }
        parent = previous;
    }

    // Unknown or restricted input must not disclose keys, labels or text.
    internal StructurePath[]? Resolve(IReadOnlyList<EditProblem> problems, Func<StructurePath,bool> mayRead)
    {
        if (problems.Count == 0) return null;
        var result = new List<StructurePath>();
        foreach (var problem in problems)
        {
            if (string.IsNullOrEmpty(problem.Code) || !lookup.TryGetValue(problem.Target, out var cell)
                || !mayRead(cell.Path) || !cell.Field.TryGetInputValue(out _)) return null;
            result.Add(cell.Path);
        }
        return result.ToArray();
    }

    // Separate, disposable shadow edit. Never invoke persistence or the UI.
    // Rebuild and run the full application check for every candidate.
    internal IReadOnlyDictionary<StructurePath,int> SingleChanges(
        int max, Func<StructurePath,bool> mayWrite, Func<bool> accepted)
    {
        var result = new Dictionary<StructurePath,int>();
        foreach (var (path, field) in Integers)
        {
            if (!mayWrite(path)) continue;
            if (!field.TryGetInputValue(out var original)) throw new NotSupportedException();
            try
            {
                for (int value = 1; value <= max; value++)
                {
                    if (value == original) continue;
                    field.Set(value);
                    if (accepted())
                    {
                        result.Add(path, value);
                        break;
                    }
                }
            }
            finally { field.Set(original); }
        }
        return result;
    }
}
