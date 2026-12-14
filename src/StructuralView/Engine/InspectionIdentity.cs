namespace Immutive.StructuralView.Engine;

internal enum EqualityPolicyKind { Default, OrdinalString, OrdinalIgnoreCaseString, Explicit, Instance }

internal interface IInspectionEquality
{
    object Comparer { get; }
    Type ValueType { get; }
    EqualityPolicyKind Kind { get; }
    string? ExplicitId { get; }
    bool SameValue(object? a, object? b);
    bool SameKey(object? a, object? b);
    int Hash(object? value);
    bool Visit(IValueVisitor visitor, in VisitPath path, object? value);
    bool Visit(IChangeVisitor visitor, in VisitPath path, object? a, object? b);
}

internal sealed class InspectionEquality<T> : IInspectionEquality
{
    private readonly IEqualityComparer<T> comparer;
    internal static readonly InspectionEquality<T> Default = new(EqualityComparer<T>.Default);

    internal InspectionEquality(IEqualityComparer<T> comparer, string? explicitId = null)
    {
        this.comparer = comparer ?? throw new ArgumentNullException(nameof(comparer));
        if (explicitId is not null)
        {
            if (string.IsNullOrWhiteSpace(explicitId))
                throw new ArgumentException("Policy ID must be nonempty.", nameof(explicitId));
            Kind = EqualityPolicyKind.Explicit;
            ExplicitId = explicitId;
        }
        else if (ReferenceEquals(comparer, EqualityComparer<T>.Default))
            Kind = EqualityPolicyKind.Default;
        else if (typeof(T) == typeof(string) && ReferenceEquals(comparer, StringComparer.Ordinal))
            Kind = EqualityPolicyKind.OrdinalString;
        else if (typeof(T) == typeof(string) && ReferenceEquals(comparer, StringComparer.OrdinalIgnoreCase))
            Kind = EqualityPolicyKind.OrdinalIgnoreCaseString;
        else
            Kind = EqualityPolicyKind.Instance;
    }

    public bool Visit(IValueVisitor visitor, in VisitPath path, object? value)
        => visitor.Value(path, (T)value!);
    public bool Visit(IChangeVisitor visitor, in VisitPath path, object? a, object? b)
        => visitor.Modified(path, (T)a!, (T)b!);

    public object Comparer => comparer;
    public Type ValueType => typeof(T);
    public EqualityPolicyKind Kind { get; }
    public string? ExplicitId { get; }
    public bool SameValue(object? a, object? b) =>
        a is null || b is null ? a is null && b is null :
        a is T x && b is T y && comparer.Equals(x, y);
    public bool SameKey(object? a, object? b)
        => (a is T || a is null && default(T) is null) &&
           (b is T || b is null && default(T) is null) &&
           comparer.Equals((T)a!, (T)b!);

    public int Hash(object? value) => value is T x ? comparer.GetHashCode(x) : 0;
}

internal static class InspectionIdentity
{
    // Boxing a present Nullable<T> produces a T. Keep the declared domain of
    // the outer scalar while using the inner policy for its boxed values.
    internal static StructureNode LiftNullable(StructureNode node, IInspectionEquality declaredPolicy)
        => node is StructureNode.Scalar scalar
            ? new StructureNode.Scalar(scalar.Segment, scalar.Value,
                new NullablePolicy(declaredPolicy, scalar.Policy), scalar.Formatter, scalar.StandardFormatter)
            : node;

    private sealed class NullablePolicy(IInspectionEquality declaredPolicy, IInspectionEquality inner) : IInspectionEquality
    {
        public Type ValueType => declaredPolicy.ValueType;
        public bool Visit(IValueVisitor visitor, in VisitPath path, object? value)
            => declaredPolicy.Visit(visitor, path, value);
        public bool Visit(IChangeVisitor visitor, in VisitPath path, object? a, object? b)
            => declaredPolicy.Visit(visitor, path, a, b);
        public object Comparer => inner.Comparer;
        public EqualityPolicyKind Kind => inner.Kind;
        public string? ExplicitId => inner.ExplicitId;
        public bool SameValue(object? a, object? b) => inner.SameValue(a, b);
        public bool SameKey(object? a, object? b) => inner.SameValue(a, b);
        public int Hash(object? value) => inner.Hash(value);
    }

    // Optional collection-level policy metadata omits the declared default.
    internal static IInspectionEquality? Create<T>(IEqualityComparer<T> comparer)
        => ReferenceEquals(comparer, EqualityComparer<T>.Default) ? null : new InspectionEquality<T>(comparer);

    internal static IInspectionEquality CreateTyped<T>(IEqualityComparer<T>? comparer = null, string? explicitId = null)
        => explicitId is null && (comparer is null || ReferenceEquals(comparer, EqualityComparer<T>.Default))
            ? InspectionEquality<T>.Default
            : new InspectionEquality<T>(comparer ?? EqualityComparer<T>.Default, explicitId);

    internal static bool SamePolicy(IInspectionEquality? a, IInspectionEquality? b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null || a.ValueType != b.ValueType || a.Kind != b.Kind) return false;
        return a.Kind switch
        {
            EqualityPolicyKind.Explicit => StringComparer.Ordinal.Equals(a.ExplicitId, b.ExplicitId),
            EqualityPolicyKind.Instance => ReferenceEquals(a.Comparer, b.Comparer),
            _ => true
        };
    }

    internal static int PolicyHash(IInspectionEquality? policy)
    {
        if (policy is null) return 0;
        int identity = policy.Kind switch
        {
            EqualityPolicyKind.Explicit => StringComparer.Ordinal.GetHashCode(policy.ExplicitId!),
            EqualityPolicyKind.Instance => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(policy.Comparer),
            _ => 0
        };
        return HashCode.Combine(policy.ValueType, policy.Kind, identity);
    }

    internal static bool Equal(IInspectionEquality? policy, object? a, object? b) =>
        policy is null ? object.Equals(a, b) : policy.SameValue(a, b);
    internal static bool KeyEqual(IInspectionEquality? policy, object? a, object? b) =>
        policy is null ? object.Equals(a, b) : policy.SameKey(a, b);
    internal static int Hash(IInspectionEquality? policy, object? value) =>
        policy is null ? value?.GetHashCode() ?? 0 : HashCode.Combine(PolicyHash(policy), policy.Hash(value));
}

/// <summary>元グループの比較意味論。</summary>
internal enum GroupKind
{
    /// <summary>宣言メンバーIDによる照合。</summary>
    Object,
    /// <summary>位置による照合。</summary>
    Sequence,
    /// <summary>キーと残存キーの相対順による照合。</summary>
    KeyedSequence,
    /// <summary>辞書キーによる照合。対応する順序付き辞書では相対順も保持。</summary>
    Map,
    /// <summary>要素の等価性による照合。</summary>
    Set
}

/// <summary>変更されたコレクション比較ポリシーの分類。</summary>
[Flags]
internal enum CollectionPolicyChange
{
    /// <summary>変更なし。</summary>
    None=0,
    /// <summary>比較ドメインの変更。</summary>
    Domain=1,
    /// <summary>キー等価性の変更。</summary>
    KeyEquality=2,
    /// <summary>値等価性の変更。</summary>
    ValueEquality=4,
    /// <summary>順序ポリシーの変更。</summary>
    Ordering=8
}

internal sealed record GroupMetadata(IInspectionEquality? Key,IInspectionEquality? Value,object? Ordering);
