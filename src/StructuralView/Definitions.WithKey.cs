using E = Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

public sealed partial class StructureView<T>
{
    /// <summary>位置で照合している一覧のキーに、要素の単一値を使います。</summary>
    /// <remarks>
    /// 最上位の一覧と、その要素の直下にある項目を指定します。キーと同じ項目の取得結果を共有します。
    /// policyId にはキーの選び方と照合規則を識別する、更新後も使える名前を指定します。
    /// </remarks>
    public StructureView<T> WithKey<TElement, TKey>(StructureRepeat<T, TElement> repeat,
        StructureField<TElement, TKey> field, IEqualityComparer<TKey>? comparer = null,
        string? policyId = null) where TKey : notnull
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(repeat);
        ArgumentNullException.ThrowIfNull(field);
        var scope = PositionalScope(repeat);
        var element = context.ChildView(repeat.Path, () => repeat.Element);
        field.Validate(element.Context);
        if (field.Path.Steps is not [string id])
            throw new ArgumentException("Use a scalar directly on the repeated element.", nameof(field));
        var item = element.ReusableSchema();
        var member = item.Member(id);
        return WithKey(scope, item, (Func<TElement, TKey>)member.Getter, comparer, policyId, member.KeyFormatter);
    }

    /// <summary>位置で照合している一覧のキーに、要素から計算した値を使います。</summary>
    /// <remarks>
    /// 最上位の一覧を指定します。関数が参照する項目は独立に取得されます。
    /// policyId を省略すると、選択の復元時に規則同士が同じ意味かどうかは検査できません。
    /// </remarks>
    public StructureView<T> WithKey<TElement, TKey>(StructureRepeat<T, TElement> repeat,
        Func<TElement, TKey> key, IEqualityComparer<TKey>? comparer = null,
        string? policyId = null) where TKey : notnull
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(repeat);
        ArgumentNullException.ThrowIfNull(key);
        var scope = PositionalScope(repeat);
        var item = context.ChildView(repeat.Path, () => repeat.Element).ReusableSchema();
        return WithKey(scope, item, key, comparer, policyId, item.KeyLabel(key));
    }

    private E.FieldDefinition PositionalScope<TElement>(StructureRepeat<T, TElement> repeat)
    {
        var scope = repeat.Validate(context);
        if (scope.Repetition?.Kind != E.GroupKind.Sequence || repeat.Path.Steps.Length != 1)
            throw new ArgumentException("Use a positional sequence directly on this view.", nameof(repeat));
        return scope;
    }

    private StructureView<T> WithKey<TElement, TKey>(E.FieldDefinition scope, E.FieldSchema<TElement> element,
        Func<TElement, TKey> key, IEqualityComparer<TKey>? comparer, string? policyId,
        Func<object?, System.Globalization.CultureInfo, string?>? formatter) where TKey : notnull
    {
        _ = E.InspectionIdentity.CreateTyped(comparer, policyId);
        var updated = ReusableSchema().WithKey(scope, element, key,
            comparer ?? EqualityComparer<TKey>.Default, policyId, formatter);
        return FromSchema(Id, updated, new(context.Family, source: context));
    }

    /// <summary>既存の一覧を、変換後のビューの照合方法で指定します。</summary>
    public StructureRepeat<T, TElement> Repeat<TElement>(StructureRepeat<T, TElement> repeat)
    {
        RequireComplete();
        ArgumentNullException.ThrowIfNull(repeat);
        repeat.Validate(context);
        if (repeat.Path.Steps.Length != 1)
            throw new ArgumentException("Use a repeat directly on this view.", nameof(repeat));
        return new(context, repeat.Path, [], context.ChildView(repeat.Path, () => repeat.Element));
    }
}
