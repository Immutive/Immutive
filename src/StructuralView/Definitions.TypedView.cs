using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

/// <summary>計算用の型で宣言した項目を、元の型の配置から選ぶための対応です。</summary>
public sealed class StructureViewFields<TItem, TView>
{
    private readonly DefinitionContext view;
    private readonly object binding;
    internal void Register(DefinitionContext target) => target.RegisterView(binding);
    internal StructureViewFields(DefinitionContext view, BulkViewMembers? members = null)
        => (this.view, binding) = (view, members ?? new object());

    /// <summary>計算モデルで宣言した単一値を指定します。子グループの単一値も選べます。</summary>
    public StructureAddedField<TItem, TValue> Get<TValue>(StructureField<TView, TValue> field)
        => Bind(field, view, binding);

    /// <summary>生成された子グループの項目を指定します。要素条件付きの選択は指定できません。</summary>
    public StructureAddedField<TItem> Get(StructureSelection<TView> field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.BindView<TItem>(view, binding);
    }

    internal static StructureAddedField<TItem, TValue> Bind<TValue>(StructureField<TView, TValue> field,
        DefinitionContext view, object binding)
    {
        ArgumentNullException.ThrowIfNull(field);
        var declared = field.Validate(view);
        if (declared.Member is not { } member || field.Path.Steps.Contains(null))
            throw new ArgumentException("Expected a scalar member outside a repeat.", nameof(field));
        return new(member, field.Path, binding);
    }
}

public sealed partial class StructureSchema<T>
{
    /// <summary>ルートから計算した別モデルの項目を追加します。変換は項目が必要になったときに共有します。</summary>
    public StructureSchema<T> Extend<TView>(StructureSchema<TView> view, Func<T, TView> map,
        out StructureViewFields<T, TView> fields)
    {
        RequireComplete();
        ValidateView(view, map);
        var next = new DefinitionContext(context.Family, source: context);
        var result = AttachView(view.MapSource(map), next);
        fields = new(view.Context);
        fields.Register(result.Context);
        return result;
    }

    /// <summary>一つの繰り返しの要素ごとに別モデルの項目を追加します。要素の照合方法は維持します。</summary>
    public StructureSchema<T> Extend<TElement, TView>(StructureRepeat<T, TElement> repeat,
        StructureSchema<TView> view, Func<TElement, TView> map, out StructureViewFields<TElement, TView> fields)
    {
        RequireComplete();
        ValidateView(view, map);
        var scope = RepeatScope(repeat);
        var result = AttachView(repeat, scope, view.MapSource(map));
        fields = new(view.Context);
        fields.Register(result.Context);
        return result;
    }

    /// <summary>繰り返しの外にあるグループに、入力ルートから計算した別モデルの項目を追加します。</summary>
    /// <remarks>グループが null の場合は変換を実行しません。</remarks>
    public StructureSchema<T> Extend<TGroup, TView>(StructureGroup<T, TGroup> group, StructureSchema<TView> view,
        Func<T, TView> map, out StructureViewFields<TGroup, TView> fields)
    {
        RequireComplete();
        ValidateView(view, map);
        var parent = GroupScope(group);
        var next = new DefinitionContext(context.Family, source: context);
        var result = AttachGroup(group, parent, view.MapSource(map), next);
        fields = new(view.Context);
        fields.Register(result.Context);
        return result;
    }

    private static void ValidateView<TItem, TView>(StructureSchema<TView> view, Func<TItem, TView> map)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(map);
        view.RequireComplete();
        if (view.schema is null)
            throw new NotSupportedException("Use a reusable object definition for the calculation model.");
    }

    private StructureSchema<T> AttachView(StructureSchema<T> extra,
        DefinitionContext next)
    {
        extra.RequireDistinctMembers(Catalog.GetChildren());
        next.IncludeMembers(extra.Context);
        next.ImportRules(DefinitionPath.Members([]), extra.Context);
        return FromCatalog(Catalog.AttachObject(null, extra.Catalog), next);
    }

    private (E.FieldDefinition Repeat, E.FieldDefinition Element, StructureSchema<TElement> Existing)
        RepeatScope<TElement>(StructureRepeat<T, TElement> repeat)
    {
        ArgumentNullException.ThrowIfNull(repeat);
        var scope = repeat.Validate(context);
        if (repeat.OuterSelectors.Any(selector => !selector.SelectsAll))
            throw new ArgumentException("Extend an unbound repeat or use All for every outer repeat.", nameof(repeat));
        var element = Catalog.GetChildren(scope.Reference).SingleOrDefault(field => field.Kind == E.FieldKind.Group)
            ?? throw new ArgumentException("Extend requires object elements.", nameof(repeat));
        return (scope, element, context.ChildSchema(repeat.Path, () => repeat.Element));
    }

    private StructureSchema<T> AttachView<TElement>(StructureRepeat<T, TElement> repeat,
        (E.FieldDefinition Repeat, E.FieldDefinition Element, StructureSchema<TElement> Existing) scope,
        StructureSchema<TElement> extra)
    {
        extra.RequireDistinctMembers(Catalog.GetChildren(scope.Element.Reference));
        var next = new DefinitionContext(context.Family, source: context);
        next.ImportRules(repeat.Path.Element(), extra.Context);
        var existing = scope.Existing;
        var childContext = new DefinitionContext(existing.Context.Family, source: existing.Context);
        childContext.IncludeMembers(extra.Context);
        childContext.ImportRules(DefinitionPath.Members([]), extra.Context);
        var child = StructureSchema<TElement>.FromCatalog(existing.Catalog.AttachObject(null, extra.Catalog), childContext);
        next.SetChildSchema(repeat.Path, child);
        return FromCatalog(Catalog.AttachElements(scope.Repeat, scope.Element, extra.Catalog), next);
    }
}

internal sealed partial class DefinitionContext
{
    // 同じ計算モデルを異なる入力変換で使っても、片方の指定を他方に適用させない。
    // 派生先に識別子のみを引き継ぎ、別の入力や計算関数は保持しない。
    private System.Collections.Immutable.ImmutableList<object>? viewBindings;
    internal void RegisterView(object binding)
        => viewBindings = (viewBindings ?? System.Collections.Immutable.ImmutableList<object>.Empty).Add(binding);
    internal void RequireView(object? binding)
    {
        if (binding is not null && viewBindings?.Contains(binding) != true)
            throw new ArgumentException("The field was added by a different view mapping.");
    }
}
