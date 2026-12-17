using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

public sealed partial class StructureSchema<T>
{
    /// <summary>元の宣言型が TItem のすべての配置に、計算モデル直下の単一値を追加します。</summary>
    /// <remarks>再帰する子孫も含みます。配置ごとに最初に必要になったときだけ変換し、全項目で共有します。
    /// 変換結果は null にできません。子グループや繰り返しを含むモデルには個別の Extend を使います。</remarks>
    public StructureSchema<T> ExtendAll<TItem, TView>(StructureSchema<TView> view, Func<TItem, TView> map,
        out StructureViewFields<TItem, TView> fields)
        => AddView(null, view, map, out fields);

    /// <summary>同じ定義を共有する配置に、計算モデル直下の単一値を追加します。</summary>
    /// <remarks>定義を共有する場合も、変換結果と失敗は入力の配置ごとに保持します。
    /// 変換結果は null にできません。子グループや繰り返しを含むモデルには個別の Extend を使います。</remarks>
    public StructureSchema<T> ExtendShared<TItem, TView>(StructureSchema<TItem> definition,
        StructureSchema<TView> view, Func<TItem, TView> map, out StructureViewFields<TItem, TView> fields)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return AddView(definition.ReusableSchema(), view, map, out fields);
    }

    private StructureSchema<T> AddView<TItem, TView>(E.FieldSchema<TItem>? definition,
        StructureSchema<TView> view, Func<TItem, TView> map, out StructureViewFields<TItem, TView> fields)
    {
        RequireComplete();
        ValidateView(view, map);
        if (view.Context.HasFixedFieldIds)
            throw new ArgumentException("A fixed field ID cannot refer to several placements.", nameof(view));
        var next = new DefinitionContext(context.Family, source: context);
        var members = new BulkViewMembers();
        var catalog = Catalog.AddScalars(definition, view.Catalog.Id, batch =>
        {
            var source = view.ReusableSchema();
            var plans = new E.Generated.GeneratedPlanContext(E.StructureConfiguration.Empty);
            var projection = new E.ScalarView<TItem, TView>(map);
            foreach (var field in view.Catalog.GetChildren())
            {
                if (field.Kind != E.FieldKind.Scalar || field.Member is not { } member ||
                    source.Member(member.Id).Bind(plans) is not { } bound || bound.Scalar() is not E.IViewScalar scalar)
                    throw new ArgumentException("A bulk view must contain only direct scalar members. Use Extend for a nested model.", nameof(view));
                var rule = view.Context.DirectRule(member.Id);
                var added = scalar.AddTo(batch, projection, field, bound.Getter!, rule);
                next.RegisterAddition(batch.Owner, added, rule?.Contract ?? field.DeclaredContract);
                members.Add(added);
            }
        });
        fields = new(view.Context, members);
        fields.Register(next);
        return FromCatalog(catalog, next);
    }
}

// 同じモデルを別の入力変換で使っても、元の項目や他の変換の指定とは混在させない。
internal sealed class BulkViewMembers
{
    private readonly Dictionary<string, E.PathSegment.Member> members = new(StringComparer.Ordinal);
    internal void Add(E.PathSegment.Member member) => members.Add(member.Id, member);
    internal E.PathSegment.Member Get(E.PathSegment.Member member) => members[member.Id];
}

internal sealed partial class DefinitionContext
{
    internal DefinitionFieldRule? DirectRule(string id) => fieldRules.GetValueOrDefault(RuleKey(new([id])));
}
