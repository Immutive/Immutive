using System.Runtime.CompilerServices;

namespace Immutive.StructuralView.Engine;

// Bind the declared scalar types once per element definition. Bound the number
// of generic arguments so wider groups keep using the ordinary member walk.
internal interface IArrayMember
{
    ArrayTraversal<T>? First<T>(ElementMember<T>[] members);
    ArrayTraversal<T>? Second<T, A>(ElementMember<T>[] members, Func<T, A> first);
    ArrayTraversal<T>? Third<T, A, B>(ElementMember<T>[] members, Func<T, A> first, Func<T, B> second);
    ArrayTraversal<T>? Fourth<T, A, B, C>(ElementMember<T>[] members, Func<T, A> first, Func<T, B> second, Func<T, C> third);
}

internal sealed partial class ScalarBinding<T> : IArrayMember
{
    ArrayTraversal<S>? IArrayMember.First<S>(ElementMember<S>[] members)
    {
        if (!UsesNativeScalarEquality || members[0].Getter is not Func<S, T> first) return null;
        return members.Length == 1 ? new ArrayTraversal<S, T, Unused, Unused, Unused>(first)
            : (members[1].Scalar as IArrayMember)?.Second(members, first);
    }

    ArrayTraversal<S>? IArrayMember.Second<S, A>(ElementMember<S>[] members, Func<S, A> first)
    {
        if (!UsesNativeScalarEquality || members[1].Getter is not Func<S, T> second) return null;
        return members.Length == 2 ? new ArrayTraversal<S, A, T, Unused, Unused>(first, second)
            : (members[2].Scalar as IArrayMember)?.Third(members, first, second);
    }

    ArrayTraversal<S>? IArrayMember.Third<S, A, B>(ElementMember<S>[] members, Func<S, A> first, Func<S, B> second)
    {
        if (!UsesNativeScalarEquality || members[2].Getter is not Func<S, T> third) return null;
        return members.Length == 3 ? new ArrayTraversal<S, A, B, T, Unused>(first, second, third)
            : (members[3].Scalar as IArrayMember)?.Fourth(members, first, second, third);
    }

    ArrayTraversal<S>? IArrayMember.Fourth<S, A, B, C>(ElementMember<S>[] members,
        Func<S, A> first, Func<S, B> second, Func<S, C> third)
        => UsesNativeScalarEquality && members[3].Getter is Func<S, T> fourth
            ? new ArrayTraversal<S, A, B, C, T>(first, second, third, fourth) : null;
}

// A value type lets the JIT eliminate unused operations from each specialization.
file readonly struct Unused;

internal abstract class ArrayTraversal<T>
{
    internal static ArrayTraversal<T>? Bind(ElementMember<T>[] members)
    {
        if (!RuntimeFeature.IsDynamicCodeCompiled || members.Length is < 1 or > 4) return null;
        // Values use declaration order. Changes use ordinal ID order. Only
        // share the traversal when the two orders agree.
        for (int i = 1; i < members.Length; i++)
            if (StringComparer.Ordinal.Compare(members[i - 1].Name.Id, members[i].Name.Id) >= 0) return null;
        return (members[0].Scalar as IArrayMember)?.First(members);
    }

    // Return the first unvisited index, or -1 when the visitor stopped.
    internal abstract int Values<TVisitor>(T[] elements, StructurePath path, MemberLayout layout, ref TVisitor state)
        where TVisitor : IStructureValueVisitor;
    internal abstract int Changes<TVisitor>(T[] before, T[] after, int count, StructurePath path, MemberLayout layout,
        ref TVisitor state) where TVisitor : IStructureChangeVisitor;
}

file sealed class ArrayTraversal<T, A, B, C, D>(Func<T, A> first, Func<T, B>? second = null,
    Func<T, C>? third = null, Func<T, D>? fourth = null) : ArrayTraversal<T>
{
    internal override int Values<TVisitor>(T[] elements, StructurePath path, MemberLayout layout, ref TVisitor state)
    {
        var a = first;
        var b = second;
        var c = third;
        var d = fourth;
        var members = layout.Members.AsSpan();
        var visitor = state;
        try
        {
            for (int i = 0; i < elements.Length; i++)
            {
                var element = elements[i];
                if (element is null) return i;
                var location = new VisitPath(path, i, null);
                var current = new StructureVisitPath(location);
                if (!visitor.Enter(current, StructureGroupKind.Object)
                    || !visitor.Value(new(location.Field(members[0])), a(element))
                    || typeof(B) != typeof(Unused) && !visitor.Value(new(location.Field(members[1])), b!(element))
                    || typeof(C) != typeof(Unused) && !visitor.Value(new(location.Field(members[2])), c!(element))
                    || typeof(D) != typeof(Unused) && !visitor.Value(new(location.Field(members[3])), d!(element))
                    || !visitor.Leave(current, StructureGroupKind.Object)) return -1;
            }
            return elements.Length;
        }
        finally { state = visitor; }
    }

    internal override int Changes<TVisitor>(T[] before, T[] after, int count, StructurePath path, MemberLayout layout,
        ref TVisitor state)
    {
        var a = first;
        var b = second;
        var c = third;
        var d = fourth;
        var members = layout.Members.AsSpan();
        var visitor = state;
        try
        {
            for (int i = 0; i < count; i++)
            {
                var left = before[i];
                var right = after[i];
                if (left is null || right is null) return i;
                if (!Change(ref visitor, path, i, members[0], a(left), a(right))
                    || typeof(B) != typeof(Unused) && !Change(ref visitor, path, i, members[1], b!(left), b(right))
                    || typeof(C) != typeof(Unused) && !Change(ref visitor, path, i, members[2], c!(left), c(right))
                    || typeof(D) != typeof(Unused) && !Change(ref visitor, path, i, members[3], d!(left), d(right))) return -1;
            }
            return count;
        }
        finally { state = visitor; }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Change<TVisitor, TValue>(ref TVisitor visitor, StructurePath path, int index,
        PathSegment.Member member, TValue before, TValue after) where TVisitor : IStructureChangeVisitor
        => EqualityComparer<TValue>.Default.Equals(before, after)
            || visitor.Modified(new(new VisitPath(path, index, null).Field(member)), before, after);
}
