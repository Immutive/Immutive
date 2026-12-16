using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Immutive.StructuralView.Engine;

// メンバーだけの経路を一度登録する。実際のキーや添字は辞書のキーに含めない。
internal readonly record struct ElementPlacement(Type Root, StructurePath Collection)
{
    internal static bool TryGet<TRule>(ImmutableDictionary<ElementPlacement, TRule> rules,
        ProjectionOrigin origin, [MaybeNullWhen(false)] out TRule result)
    {
        if (!rules.IsEmpty && origin.Node.Segment is PathSegment.Key or PathSegment.Index &&
            origin.Path.Parent is { IsRoot: false } parent)
        {
            var first = parent;
            while (first.Count > 1)
            {
                if (first.LastSegment is not PathSegment.Member) break;
                first = first.Parent!;
            }
            if (first.LastSegment is PathSegment.Member { PresentationOwner: { } owner })
                return rules.TryGetValue(new(owner, parent), out result);
        }
        result = default;
        return false;
    }
}
