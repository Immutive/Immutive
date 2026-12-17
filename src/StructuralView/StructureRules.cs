using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using Immutive.StructuralView.Engine;

namespace Immutive.StructuralView;

/// <summary>Reflection で作るスキーマに、宣言型やメンバーごとの規則を登録します。</summary>
/// <remarks>定義時に規則を確定します。登録する関数と比較器は入力ごとに安定した結果を返すものを使ってください。</remarks>
public sealed class StructureRules
{
    internal StructureRules() { }
    private readonly Dictionary<RuleAddress, OptionRule> rules = [];

    /// <summary>指定した宣言型の設定スコープを取得します。</summary>
    /// <typeparam name="T">対象の宣言型。</typeparam>
    public StructureTypeRules<T> For<T>() => new(this);

    /// <summary>現在の設定から独立した不変スナップショットを生成します。</summary>
    internal StructureConfiguration Build() => rules.Count == 0 ? StructureConfiguration.Empty : new(rules);

    internal void Add(Type type, MemberInfo? member, OptionAxis axis, object value)
    {
        var address = new RuleAddress(type, member, axis);
        if (rules.TryGetValue(address, out var existing))
        {
            if (ReferenceEquals(existing.Value, value) ||
                value is Enum && existing.Value.Equals(value) ||
                value is string text && existing.Value is string previous && StringComparer.Ordinal.Equals(text, previous))
                return;
            throw new InvalidOperationException($"Conflicting {axis} rules for {type}.{member?.Name ?? "(type)"}.");
        }
        rules.Add(address, new(value));
    }
}

/// <summary>宣言型 T に一致するすべての配置に適用する規則です。</summary>
public sealed class StructureTypeRules<T>
{
    private readonly StructureRules builder;
    internal StructureTypeRules(StructureRules builder) => this.builder = builder;

    /// <summary>直接の宣言メンバーを設定します。</summary>
    /// <typeparam name="TValue">メンバーの宣言型。</typeparam>
    /// <param name="selector">直接のメンバーを選ぶ式。</param>
    public StructureMemberRules<T, TValue> Member<TValue>(Expression<Func<T, TValue>> selector)
        => new(builder, InspectionSelector.Resolve(selector));

    /// <summary>値全体を一つの単一値として扱います。</summary>
    public StructureTypeRules<T> AsScalar() => Set(OptionAxis.Decomposition, Decomposition.Atomic);
    /// <summary>対応する宣言型の構造展開を明示します。</summary>
    public StructureTypeRules<T> AsStructure() => Set(OptionAxis.Decomposition, Decomposition.Structural);

    /// <summary>単一値を比較する規則を指定します。</summary>
    /// <param name="comparer">安定した等価性・ハッシュの比較器。</param>
    /// <param name="policyId">定義にも比較 ID として記録する、比較規則の任意の非空 ID。</param>
    public StructureTypeRules<T> Equality(IEqualityComparer<T> comparer, string? policyId = null)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        _ = InspectionIdentity.CreateTyped(comparer, policyId);
        return Set(OptionAxis.Equality, new EqualityRule<T>(comparer, policyId));
    }

    /// <summary>一覧の要素を直接のメンバーで照合します。</summary>
    /// <typeparam name="TKey">非nullのキー型。</typeparam>
    /// <param name="selector">直接メンバーを指定する式。</param>
    /// <param name="comparer">キーの等価性比較器。nullは既定。</param>
    /// <param name="policyId">比較ポリシーの任意ID。</param>
    public StructureTypeRules<T> KeyMember<TKey>(Expression<Func<T, TKey>> selector,
        IEqualityComparer<TKey>? comparer = null, string? policyId = null) where TKey : notnull
    {
        _ = InspectionIdentity.CreateTyped(comparer, policyId);
        return Set(OptionAxis.Identity, KeyRules.Single<T, TKey>(InspectionSelector.Resolve(selector), comparer, policyId));
    }

    /// <summary>一覧の要素を安定した計算キーで照合します。</summary>
    /// <typeparam name="TKey">非nullのキー型。</typeparam>
    /// <param name="selector">非nullで一意なキーを返す関数。</param>
    /// <param name="comparer">キーの等価性比較器。nullは既定。</param>
    /// <param name="policyId">比較ポリシーの任意ID。</param>
    public StructureTypeRules<T> KeyBy<TKey>(Func<T, TKey> selector,
        IEqualityComparer<TKey>? comparer = null, string? policyId = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(selector);
        _ = InspectionIdentity.CreateTyped(comparer, policyId);
        return Set(OptionAxis.Identity, new ComputedKeyRule<T, TKey>(selector, comparer ?? EqualityComparer<TKey>.Default, policyId));
    }

    /// <summary>位置による要素照合を指定します。</summary>
    public StructureTypeRules<T> Positional() => Set(OptionAxis.Identity, new PositionalRule<T>());

    private StructureTypeRules<T> Set(OptionAxis axis, object value)
    {
        builder.Add(typeof(T), null, axis, value);
        return this;
    }
}

/// <summary>宣言型 T の直接のメンバーに適用する規則です。</summary>
public sealed class StructureMemberRules<T, TValue>
{
    private readonly StructureRules builder;
    private readonly MemberInfo member;
    internal StructureMemberRules(StructureRules builder, MemberInfo member)
    {
        this.builder = builder;
        this.member = member;
    }

    /// <summary>元の比較・検査対象から除外します。後段の投影では復元できません。</summary>
    public StructureMemberRules<T, TValue> Ignore() => Set(OptionAxis.Inclusion, MemberInclusion.Ignore);
    /// <summary>比較対象からの除外を解除します。</summary>
    public StructureMemberRules<T, TValue> Include() => Set(OptionAxis.Inclusion, MemberInclusion.Include);
    /// <summary>値全体を一つの単一値として扱います。</summary>
    public StructureMemberRules<T, TValue> AsScalar() => Set(OptionAxis.Decomposition, Decomposition.Atomic);
    /// <summary>対応する宣言型の構造展開を明示します。</summary>
    public StructureMemberRules<T, TValue> AsStructure() => Set(OptionAxis.Decomposition, Decomposition.Structural);

    /// <summary>単一値を比較する規則を指定します。</summary>
    /// <param name="comparer">安定した等価性・ハッシュの比較器。</param>
    /// <param name="policyId">定義にも比較 ID として記録する、比較規則の任意の非空 ID。</param>
    public StructureMemberRules<T, TValue> Equality(IEqualityComparer<TValue> comparer, string? policyId = null)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        _ = InspectionIdentity.CreateTyped(comparer, policyId);
        return Set(OptionAxis.Equality, new EqualityRule<TValue>(comparer, policyId));
    }

    /// <summary>この一覧に限って要素の比較や照合方法を指定します。</summary>
    /// <typeparam name="TElement">要素の宣言型。</typeparam>
    [RequiresUnreferencedCode("Reflection schemas require collection metadata.")]
    public StructureElementRules<T, TElement> Elements<TElement>()
    {
        var descriptor = ReflectionDescriptor.Get(typeof(TValue));
        if (descriptor.Shape != SchemaShape.Sequence)
            throw new InvalidOperationException(
                $"{typeof(T).Name}.{member.Name} has shape {descriptor.Shape}. Elements<TElement>() requires a sequence.");
        if (descriptor.Arguments[0] != typeof(TElement))
            throw new InvalidOperationException(
                $"{typeof(T).Name}.{member.Name} declares elements of type {descriptor.Arguments[0]}. " +
                $"Elements<TElement>() requires that exact type, but received {typeof(TElement)}.");
        return new(builder, member);
    }

    private StructureMemberRules<T, TValue> Set(OptionAxis axis, object value)
    {
        builder.Add(typeof(T), member, axis, value);
        return this;
    }
}

/// <summary>指定した一覧の各要素に適用する規則です。</summary>
public sealed class StructureElementRules<T, TElement>
{
    private readonly StructureRules builder;
    private readonly MemberInfo member;
    internal StructureElementRules(StructureRules builder, MemberInfo member)
    {
        this.builder = builder;
        this.member = member;
    }

    /// <summary>各要素を一つの単一値として扱います。</summary>
    public StructureElementRules<T, TElement> AsScalar()
        => Set(OptionAxis.ElementDecomposition, Decomposition.Atomic);

    /// <summary>各要素の構造を展開します。</summary>
    public StructureElementRules<T, TElement> AsStructure()
        => Set(OptionAxis.ElementDecomposition, Decomposition.Structural);

    /// <summary>各要素を単一値として比較する規則を指定します。キーの照合には使いません。</summary>
    /// <param name="comparer">安定した等価性・ハッシュの比較器。</param>
    /// <param name="policyId">定義にも比較 ID として記録する、比較規則の任意の非空 ID。</param>
    public StructureElementRules<T, TElement> Equality(IEqualityComparer<TElement> comparer, string? policyId = null)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        _ = InspectionIdentity.CreateTyped(comparer, policyId);
        return Set(OptionAxis.ElementEquality, new EqualityRule<TElement>(comparer, policyId));
    }

    /// <summary>位置による要素照合を指定します。</summary>
    public StructureElementRules<T, TElement> Positional()
        => Set(new PositionalRule<TElement>());

    /// <summary>一覧の要素を直接のメンバーで照合します。</summary>
    /// <typeparam name="TKey">非nullのキー型。</typeparam>
    /// <param name="selector">直接メンバーを指定する式。</param>
    /// <param name="comparer">キーの等価性比較器。nullは既定。</param>
    /// <param name="policyId">比較ポリシーの任意ID。</param>
    public StructureElementRules<T, TElement> KeyMember<TKey>(Expression<Func<TElement, TKey>> selector,
        IEqualityComparer<TKey>? comparer = null, string? policyId = null) where TKey : notnull
    {
        _ = InspectionIdentity.CreateTyped(comparer, policyId);
        return Set(KeyRules.Single<TElement, TKey>(InspectionSelector.Resolve(selector), comparer, policyId));
    }

    /// <summary>一覧の要素を安定した計算キーで照合します。</summary>
    /// <typeparam name="TKey">非nullのキー型。</typeparam>
    /// <param name="selector">非nullで一意なキーを返す関数。</param>
    /// <param name="comparer">キーの等価性比較器。nullは既定。</param>
    /// <param name="policyId">比較ポリシーの任意ID。</param>
    public StructureElementRules<T, TElement> KeyBy<TKey>(Func<TElement, TKey> selector,
        IEqualityComparer<TKey>? comparer = null, string? policyId = null) where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(selector);
        _ = InspectionIdentity.CreateTyped(comparer, policyId);
        return Set(new ComputedKeyRule<TElement, TKey>(selector, comparer ?? EqualityComparer<TKey>.Default, policyId));
    }

    private StructureElementRules<T, TElement> Set(IKeyRule<TElement> rule) => Set(OptionAxis.Identity, rule);

    private StructureElementRules<T, TElement> Set(OptionAxis axis, object rule)
    {
        builder.Add(typeof(T), member, axis, rule);
        return this;
    }
}
