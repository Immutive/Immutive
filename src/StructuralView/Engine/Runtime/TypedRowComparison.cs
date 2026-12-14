namespace Immutive.StructuralView.Engine;

// The result/comparison model depends only on this internal value-plane
// contract, never on the generated or reflection execution plans.
internal readonly record struct ScalarRow(PathSegment Segment, DeferredItems<StructureNode> Members);

internal interface ITypedRows
{
    // Only for rows where all members are scalar and share this tree's node slots.
    ScalarRow? GetScalarRow(int index) => null;
    // Only complete scalar members of the same rows may share the typed slots.
    ITypedRows? SelectMembers(string[] ids) => null;
    // A null result for an individual row requests normal traversal (null, cycle or depth limit).
    Func<int,StructureNode?>? BindScalar(string member) => null;
    Func<int,bool?>? BindPredicate(string member, Func<object?,bool> test) => null;
    ITypedRowComparison? BindComparison(ITypedRows other,StructurePath path,int count,Func<int,(int Before,int After)>? match=null);
}

// A typed single-side value cache owned by the inspection tree. The scalar
// node is a lazy view of the same slot, not a separate evaluation.
internal interface ITypedColumn
{
    bool? TryEqual(int index,ITypedColumn other,int otherIndex);
    object? Value(int index);
    StructureNode Node(int index);
}

// Typed access to the actual original source slot, not reconstructed values.
internal interface IElementSlots<T>
{
    T GetElement(int slot);
}

internal sealed class ElementSlots<T>(Func<int,T> read):IElementSlots<T>
{
    public T GetElement(int slot)=>read(slot);
}

internal interface ITypedRowComparison
{
    bool IsScalarElement => false;
    int MemberCount { get; }
    bool SupportsRow(int index);
    int MemberIndex(int orderedMember);
    Change? GetChange(int index,int orderedMember);
}


// Optional bulk traversal of matched positional scalar elements.
internal interface IScalarRangeComparison
{
    int MatchedCount { get; }
    IEnumerable<Change> EnumerateMatchedChanges();
}
