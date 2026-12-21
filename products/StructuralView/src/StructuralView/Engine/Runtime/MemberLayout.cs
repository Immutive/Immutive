using System.Collections.Immutable;

namespace Immutive.StructuralView.Engine;

// Only declaration metadata may be shared across inputs. Keep the original
// slots for traversal and calculate the ordinal order only for comparison.
internal sealed class MemberLayout
{
    internal ImmutableArray<PathSegment.Member> Members { get; }
    private readonly Dictionary<string,int>? indices;
    private ImmutableArray<int> order;

    internal MemberLayout(ImmutableArray<PathSegment.Member> members)
    {
        Members = members;
        if (members.Length > 8) indices = new(members.Length, StringComparer.Ordinal);
        for (int i = 0; i < members.Length; i++)
        {
            if (indices is not null)
            {
                if (!indices.TryAdd(members[i].Id, i)) throw new ArgumentException("Duplicate member identities.");
                continue;
            }
            for (int j = 0; j < i; j++)
                if (members[j].Id == members[i].Id) throw new ArgumentException("Duplicate member identities.");
        }
    }

    internal int Find(string id)
    {
        if (indices is not null) return indices.GetValueOrDefault(id, -1);
        for (int i = 0; i < Members.Length; i++)
            if (Members[i].Id == id) return i;
        return -1;
    }

    internal ImmutableArray<int> Order
    {
        get
        {
            if (order.IsDefault)
                ImmutableInterlocked.InterlockedInitialize(ref order, Enumerable.Range(0, Members.Length)
                    .OrderBy(i => Members[i].Id, StringComparer.Ordinal).ToImmutableArray());
            return order;
        }
    }
}
