using System.Collections.Frozen;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;



namespace Immutive.StructuralView.Engine;

/// <summary>Immutable per-operation configuration. Comparers and delegates supplied by
/// callers must themselves be stable and thread-safe.</summary>
internal sealed class StructureConfiguration
{
    internal StructureConfiguration(Dictionary<RuleAddress, OptionRule> rules)
        => Rules = rules.ToFrozenDictionary();

    internal FrozenDictionary<RuleAddress, OptionRule> Rules { get; }

    // Cache ownership follows the immutable options snapshot. Weak keys avoid
    // rooting otherwise collectible schema types or generated descriptor sets.
    private readonly ConditionalWeakTable<object,Lazy<object>> plans = new();
    // The plan depends on the schema and immutable settings, never on an input.
    // Only a cache miss needs a closure. Lazy publishes both results and failures.
    internal TPlan GetPlan<TKey, TPlan>(TKey key, Func<TKey, StructureConfiguration, TPlan> bind)
        where TKey : class where TPlan : class
        => (TPlan)plans.GetOrAdd(key, static (schema, state) =>
            new Lazy<object>(() => state.Bind((TKey)schema, state.Options)),
            (Bind: bind, Options: this)).Value;

    internal void ValidateMembers(Type owner,IEnumerable<MemberInfo> members)
    {
        var available=members.ToArray();
        foreach(var pair in Rules)
            if(pair.Key.DeclaredType==owner&&pair.Key.Member is MemberInfo member&&!available.Any(candidate=>RuleAddress.SameMember(candidate,member)))
                throw new NotSupportedException($"No effective declared member for {owner}.{member.Name}.");
    }

    // The containing declared type scopes a selected member; type-level
    // decomposition/equality/formatting are scoped to its declared value type.
    internal object? Resolve(Type containingType, MemberInfo? member, Type valueType,
        OptionAxis axis, object? memberAttribute = null, object? typeAttribute = null,
        object? defaultValue = null)
    {
        if (member is not null && Rules.TryGetValue(new(containingType,member,axis),out var local))
            return local.Value;
        if (Rules.TryGetValue(new(valueType,null,axis),out var global))
            return global.Value;
        return memberAttribute ?? typeAttribute ?? defaultValue;
    }

    /// <summary>既定設定を表す不変インスタンス。</summary>
    public static StructureConfiguration Empty { get; } = new([]);
    /// <summary>独立した設定Builderを生成します。</summary>
    public static StructureConfigurationBuilder CreateBuilder() => new();
}

internal enum OptionAxis { Inclusion, Decomposition, Equality, Identity }
internal enum MemberInclusion { Include, Ignore }
internal enum Decomposition { Atomic, Structural }

internal readonly record struct RuleAddress(Type DeclaredType, MemberInfo? Member, OptionAxis Axis)
{
    // Reflection may expose the same inherited member through a different
    // ReflectedType. The declared slot, not that lookup context, is its identity.
    internal static bool SameMember(MemberInfo? a,MemberInfo? b)
        => ReferenceEquals(a,b)||a is not null&&b is not null&&
            a.DeclaringType==b.DeclaringType&&a.MemberType==b.MemberType&&
            StringComparer.Ordinal.Equals(a.Name,b.Name);

    public bool Equals(RuleAddress other)
        => DeclaredType==other.DeclaredType&&Axis==other.Axis&&SameMember(Member,other.Member);
    public override int GetHashCode()
        => HashCode.Combine(DeclaredType,Axis,Member?.DeclaringType,Member?.MemberType,Member?.Name);
}
internal sealed record OptionRule(object Value);

// The backend provides accessors; rule registration supplies the closed typed
// composition. This does not require runtime tuple construction or Compile().
internal interface IKeyAccessorSource<T>
{
    Func<T,TValue> Get<TValue>(MemberInfo member);
    Func<object?,CultureInfo,string?>? GetKeyFormatter(MemberInfo member);
}

internal interface IKeyPlanFactory<T,TPlan>
{
    TPlan Positional();
    TPlan Keyed<TKey>(Func<T,TKey> key, IEqualityComparer<TKey> comparer,
        string? policyId,Func<object?,CultureInfo,string?>? standardFormatter,MemberInfo? directMember=null) where TKey:notnull;
}

internal interface IKeyRule<T>
{
    Type KeyType { get; }
    TPlan Bind<TPlan>(IKeyAccessorSource<T> accessors, IKeyPlanFactory<T,TPlan> factory);
}

internal sealed record PositionalRule<T> : IKeyRule<T>
{
    public Type KeyType => typeof(void);
    public TPlan Bind<TPlan>(IKeyAccessorSource<T> accessors,IKeyPlanFactory<T,TPlan> factory)
        => factory.Positional();
}

internal sealed record KeyRule<T,TKey>(MemberInfo First, MemberInfo? Second,
    IEqualityComparer<TKey> Comparer,string? PolicyId,
    Func<IKeyAccessorSource<T>,Func<T,TKey>> BindKey) : IKeyRule<T> where TKey:notnull
{
    public Type KeyType => typeof(TKey);
    internal IInspectionEquality Policy => InspectionIdentity.CreateTyped(Comparer,PolicyId);
    public TPlan Bind<TPlan>(IKeyAccessorSource<T> accessors,IKeyPlanFactory<T,TPlan> factory)
        => factory.Keyed(BindKey(accessors),Comparer,PolicyId,
            Second is null?accessors.GetKeyFormatter(First):null,Second is null?First:null);
}

internal sealed record ComputedKeyRule<T,TKey>(Func<T,TKey> Selector,
    IEqualityComparer<TKey> Comparer, string? PolicyId) : IKeyRule<T> where TKey:notnull
{
    public Type KeyType => typeof(TKey);

    public TPlan Bind<TPlan>(IKeyAccessorSource<T> accessors, IKeyPlanFactory<T,TPlan> factory)
        => factory.Keyed(value =>
        {
            if (value is null) throw new ArgumentException("A keyed sequence element cannot be null.");
            var key = Selector(value);
            if (key is null) throw new ArgumentException("Element keys cannot be null.");
            return key;
        }, Comparer, PolicyId, null);
}

internal static class KeyRules
{
    internal static KeyRule<T,K> Single<T,K>(MemberInfo member,IEqualityComparer<K>? comparer,string? policyId)
        where K:notnull
        => new(member,null,comparer??EqualityComparer<K>.Default,policyId,source=>
        {
            var read=source.Get<K>(member);
            return value=>
            {
                if(value is null)throw new ArgumentException("A keyed sequence element cannot be null.");
                var key=read(value);
                if(key is null)throw new ArgumentException("Element keys cannot be null.");
                return key;
            };
        });


}

/// <summary>Mutable configuration builder. Build creates an independent immutable snapshot.</summary>
internal sealed class StructureConfigurationBuilder
{
    internal StructureConfigurationBuilder() { }
    private readonly Dictionary<RuleAddress, OptionRule> rules = [];

    /// <summary>指定した宣言型の設定スコープを取得します。</summary>
    /// <typeparam name="T">対象の宣言型。</typeparam>
    public StructureTypeScope<T> For<T>() => new(this);

    /// <summary>現在の設定から独立した不変スナップショットを生成します。</summary>
    public StructureConfiguration Build() => rules.Count == 0 ? StructureConfiguration.Empty : new(rules);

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

/// <summary>Configuration of the exact declared type T.</summary>
internal sealed class StructureTypeScope<T>
{
    private readonly StructureConfigurationBuilder builder;
    internal StructureTypeScope(StructureConfigurationBuilder builder) => this.builder = builder;

    /// <summary>直接の宣言メンバーを設定します。</summary>
    /// <typeparam name="TValue">メンバーの宣言型。</typeparam>
    /// <param name="selector">直接のメンバーを選ぶ式。</param>
    public StructureMemberScope<T,TValue> Member<TValue>(Expression<Func<T,TValue>> selector)
        => new(builder, InspectionSelector.Resolve(selector));

    /// <summary>値を構造展開せず型付きScalarとして扱います。</summary>
    public StructureTypeScope<T> AsScalar() => Set(OptionAxis.Decomposition, Decomposition.Atomic);
    /// <summary>対応する宣言型の構造展開を明示します。</summary>
    public StructureTypeScope<T> AsStructure() => Set(OptionAxis.Decomposition, Decomposition.Structural);

    /// <summary>Scalarの型付き等価性を設定します。</summary>
    /// <param name="comparer">安定した等価性・ハッシュの比較器。</param>
    /// <param name="policyId">比較ポリシーを識別する任意の非空ID。</param>
    public StructureTypeScope<T> Equality(IEqualityComparer<T> comparer, string? policyId = null)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        _ = InspectionIdentity.CreateTyped(comparer, policyId);
        return Set(OptionAxis.Equality, new EqualityRule<T>(comparer, policyId));
    }

    /// <summary>直接の宣言メンバーをコレクション要素のIdentityとして設定します。</summary>
    /// <typeparam name="TKey">非nullのキー型。</typeparam>
    /// <param name="selector">直接メンバーを指定する式。</param>
    /// <param name="comparer">キーの等価性比較器。nullは既定。</param>
    /// <param name="policyId">比較ポリシーの任意ID。</param>
    public StructureTypeScope<T> KeyMember<TKey>(Expression<Func<T,TKey>> selector,
        IEqualityComparer<TKey>? comparer = null, string? policyId = null) where TKey:notnull
    {
        _ = InspectionIdentity.CreateTyped(comparer,policyId);
        return Set(OptionAxis.Identity,KeyRules.Single<T,TKey>(InspectionSelector.Resolve(selector),comparer,policyId));
    }

    /// <summary>安定した計算キーを要素のIdentityとして設定します。</summary>
    /// <typeparam name="TKey">非nullのキー型。</typeparam>
    /// <param name="selector">非nullで一意なキーを返す関数。</param>
    /// <param name="comparer">キーの等価性比較器。nullは既定。</param>
    /// <param name="policyId">比較ポリシーの任意ID。</param>
    public StructureTypeScope<T> KeyBy<TKey>(Func<T,TKey> selector,
        IEqualityComparer<TKey>? comparer = null, string? policyId = null) where TKey:notnull
    {
        ArgumentNullException.ThrowIfNull(selector);
        _ = InspectionIdentity.CreateTyped(comparer,policyId);
        return Set(OptionAxis.Identity,new ComputedKeyRule<T,TKey>(selector,comparer??EqualityComparer<TKey>.Default,policyId));
    }

    /// <summary>位置による要素照合を指定します。</summary>
    public StructureTypeScope<T> Positional() => Set(OptionAxis.Identity,new PositionalRule<T>());

    private StructureTypeScope<T> Set(OptionAxis axis, object value)
    {
        builder.Add(typeof(T),null,axis,value);
        return this;
    }
}

/// <summary>Per-member configuration scoped to the declared containing type T.</summary>
internal sealed class StructureMemberScope<T,TValue>
{
    private readonly StructureConfigurationBuilder builder;
    private readonly MemberInfo member;
    internal StructureMemberScope(StructureConfigurationBuilder builder, MemberInfo member)
    {
        this.builder=builder;
        this.member=member;
    }

    /// <summary>元の比較・検査対象から除外します。後段の投影では復元できません。</summary>
    public StructureMemberScope<T,TValue> Ignore() => Set(OptionAxis.Inclusion,MemberInclusion.Ignore);
    /// <summary>比較対象からの除外を解除します。</summary>
    public StructureMemberScope<T,TValue> Include() => Set(OptionAxis.Inclusion,MemberInclusion.Include);
    /// <summary>値を構造展開せず型付きScalarとして扱います。</summary>
    public StructureMemberScope<T,TValue> AsScalar() => Set(OptionAxis.Decomposition,Decomposition.Atomic);
    /// <summary>対応する宣言型の構造展開を明示します。</summary>
    public StructureMemberScope<T,TValue> AsStructure() => Set(OptionAxis.Decomposition,Decomposition.Structural);

    /// <summary>Scalarの型付き等価性を設定します。</summary>
    /// <param name="comparer">安定した等価性・ハッシュの比較器。</param>
    /// <param name="policyId">比較ポリシーを識別する任意の非空ID。</param>
    public StructureMemberScope<T,TValue> Equality(IEqualityComparer<TValue> comparer, string? policyId = null)
    {
        ArgumentNullException.ThrowIfNull(comparer);
        _ = InspectionIdentity.CreateTyped(comparer,policyId);
        return Set(OptionAxis.Equality,new EqualityRule<TValue>(comparer,policyId));
    }

    /// <summary>指定コレクションメンバーの要素Identity設定を取得します。</summary>
    /// <typeparam name="TElement">要素の宣言型。</typeparam>
    public StructureElementScope<T,TElement> Elements<TElement>()
    {
        if (!typeof(IReadOnlyCollection<TElement>).IsAssignableFrom(typeof(TValue)) ||
            typeof(IReadOnlySet<TElement>).IsAssignableFrom(typeof(TValue)) ||
            typeof(TValue).GetInterfaces().Append(typeof(TValue)).Any(i=>i.IsGenericType &&
                i.GetGenericTypeDefinition()==typeof(IReadOnlyDictionary<,>)))
            throw new InvalidOperationException("Explicit element keys require a compatible declared sequence.");
        return new(builder,member);
    }

    private StructureMemberScope<T,TValue> Set(OptionAxis axis,object value)
    {
        builder.Add(typeof(T),member,axis,value);
        return this;
    }
}

/// <summary>Identity override for a specific declared collection member.</summary>
internal sealed class StructureElementScope<T,TElement>
{
    private readonly StructureConfigurationBuilder builder;
    private readonly MemberInfo member;
    internal StructureElementScope(StructureConfigurationBuilder builder,MemberInfo member)
    {
        this.builder=builder;
        this.member=member;
    }

    /// <summary>位置による要素照合を指定します。</summary>
    public StructureElementScope<T,TElement> Positional()
        => Set(new PositionalRule<TElement>());

    /// <summary>直接の宣言メンバーをコレクション要素のIdentityとして設定します。</summary>
    /// <typeparam name="TKey">非nullのキー型。</typeparam>
    /// <param name="selector">直接メンバーを指定する式。</param>
    /// <param name="comparer">キーの等価性比較器。nullは既定。</param>
    /// <param name="policyId">比較ポリシーの任意ID。</param>
    public StructureElementScope<T,TElement> KeyMember<TKey>(Expression<Func<TElement,TKey>> selector,
        IEqualityComparer<TKey>? comparer = null, string? policyId = null) where TKey:notnull
    {
        _ = InspectionIdentity.CreateTyped(comparer,policyId);
        return Set(KeyRules.Single<TElement,TKey>(InspectionSelector.Resolve(selector),comparer,policyId));
    }

    /// <summary>安定した計算キーを要素のIdentityとして設定します。</summary>
    /// <typeparam name="TKey">非nullのキー型。</typeparam>
    /// <param name="selector">非nullで一意なキーを返す関数。</param>
    /// <param name="comparer">キーの等価性比較器。nullは既定。</param>
    /// <param name="policyId">比較ポリシーの任意ID。</param>
    public StructureElementScope<T,TElement> KeyBy<TKey>(Func<TElement,TKey> selector,
        IEqualityComparer<TKey>? comparer = null, string? policyId = null) where TKey:notnull
    {
        ArgumentNullException.ThrowIfNull(selector);
        _ = InspectionIdentity.CreateTyped(comparer,policyId);
        return Set(new ComputedKeyRule<TElement,TKey>(selector,comparer??EqualityComparer<TKey>.Default,policyId));
    }

    private StructureElementScope<T,TElement> Set(IKeyRule<TElement> rule)
    {
        builder.Add(typeof(T),member,OptionAxis.Identity,rule);
        return this;
    }
}
