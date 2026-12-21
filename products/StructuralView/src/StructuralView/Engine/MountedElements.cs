namespace Immutive.StructuralView.Engine;

internal interface IMountSource : ITypedElements
{
    bool IsValid(int index);
    PathSegment ElementSegment(int index);
}

// A view mounted on a repeated object has one conversion per source element.
// Both ordinary tree access and comparison share the same slots, including failures.
internal abstract class MountedElements : ITypedElements
{
    private readonly IMountSource? source;
    protected readonly PathSegment.Member member;
    private object? storage;

    protected MountedElements(IMountSource? source, PathSegment.Member member)
        => (this.source, this.member) = (source, member);

    // Only expose the comparison path for a source that supports typed access.
    internal ITypedElements? Projection => source is null ? null : this;
    protected abstract StructureNode ReadView(int index);

    // If the ordinary member has already run (for example, Values before
    // CompareTrees), its node owns the result. Never create a second cache.
    internal DeferredInspectionList<StructureNode>? SharedViews()
        => (Volatile.Read(ref storage) ?? Interlocked.CompareExchange(ref storage, this, null))
            as DeferredInspectionList<StructureNode>;

    private StructureNode View(int index) => ((DeferredInspectionList<StructureNode>)storage!)[index];
    internal string Name => member.Id;

    public ITypedElements? SelectMembers(string[] ids) => source?.SelectMembers(ids);
    public IElementComparison? BindComparison(ITypedElements other, StructurePath path, int count,
        Func<int, (int Before, int After)>? match = null) => null;

    internal ITypedElements? SelectView(string[] ids, int count)
    {
        Array.Sort(ids, StringComparer.Ordinal);
        for (int i = 1; i < ids.Length; i++)
            if (ids[i] == ids[i - 1]) return null;
        var cache = Volatile.Read(ref storage) ?? Interlocked.CompareExchange(ref storage,
            new DeferredInspectionList<StructureNode>(count, ReadView), null);
        return ReferenceEquals(cache, this) ? null : new Selection(this, ids);
    }

    private sealed class Selection(MountedElements owner, string[] ids) : ITypedElements
    {
        private MountedElements Source => owner;
        private string[] Names => ids;

        public IElementComparison? BindComparison(ITypedElements other, StructurePath path, int count,
            Func<int, (int Before, int After)>? match = null)
            => other is Selection right && ReferenceEquals(owner.member, right.Source.member)
                && ids.AsSpan().SequenceEqual(right.Names)
                ? new Comparison(owner, right.Source, ids, path, count, match) : null;
    }

    // Only matched objects with a single selected namespace and direct scalar
    // fields can skip the element and namespace alignment nodes. Missing elements,
    // null inputs and null views all use the ordinary tree comparison.
    internal sealed class Comparison(MountedElements before, MountedElements after, string[] ids,
        StructurePath path, int count, Func<int, (int Before, int After)>? match) : IMemberComparison
    {
        private DeferredInspectionList<Change?>[]? changes;

        public int MemberCount => ids.Length;

        public int MemberIndex(int orderedMember, StructureNode.Group group) => group.FindMember(ids[orderedMember]);

        private (int Before, int After) Pair(int index) => match?.Invoke(index) ?? (index, index);

        public bool SupportsElement(int index)
        {
            if (index >= count) return false;
            var (b, a) = Pair(index);
            return b >= 0 && a >= 0 && before.source!.IsValid(b) && after.source!.IsValid(a)
                && before.View(b) is StructureNode.Group { Kind: GroupKind.Object }
                && after.View(a) is StructureNode.Group { Kind: GroupKind.Object };
        }

        public Change? GetChange(int index, int orderedMember) =>
            (Volatile.Read(ref changes) ?? CreateChanges())[orderedMember][index];

        private DeferredInspectionList<Change?>[] CreateChanges()
        {
            var candidate = Array.ConvertAll(ids, id => new DeferredInspectionList<Change?>(count, i =>
            {
                var (b, a) = Pair(i);
                var left = Get(before.View(b), id);
                var right = Get(after.View(a), id);
                if (ReferenceEquals(left, right) || left.ContentEquals(right)) return null;
                var location = path.Append(after.source!.ElementSegment(a)).Append(after.member).Append(right.Segment);
                return new Change.Modified(location, left, right);
            }));
            return Interlocked.CompareExchange(ref changes, candidate, null) ?? candidate;
        }

        private static StructureNode Get(StructureNode view, string id)
        {
            var group = (StructureNode.Group)view;
            return group.Children[group.FindMember(id)];
        }
    }
}

// A pure projection of an already memoized item must not cache an exception
// from a nested read of an in-progress slot. The source owns any real failure.
internal sealed class ProjectedItems<T>(int length, Func<int, T> project) : DeferredItems<T>(length) where T : class
{
    private Func<int, T>? read = project;
    private readonly T?[] results = new T?[length];
    private int remaining = length;
    public override T this[int index]
    {
        get
        {
            var current = Volatile.Read(ref read);
            if (Volatile.Read(ref results[index]) is { } result) return result;
            var created = current!(index);
            if (Interlocked.CompareExchange(ref results[index], created, null) is { } existing) return existing;
            if (Interlocked.Decrement(ref remaining) == 0) Volatile.Write(ref read, null);
            return created;
        }
    }
}
