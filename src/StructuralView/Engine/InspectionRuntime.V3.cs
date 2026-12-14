using System.Collections.Immutable;
using System.Globalization;
using Node = StructuralView.Engine.StructureNode;
using Segment = StructuralView.Engine.PathSegment;

namespace StructuralView.Engine;

internal static partial class InspectionRuntime
{
    private static Node ApplyScalarPolicy(Node node, IInspectionEquality? policy)
        => policy is null ? node : node is Node.Scalar scalar
            ? new Node.Scalar(scalar.Segment, scalar.Value, policy, scalar.Formatter, scalar.StandardFormatter)
            : throw new InvalidOperationException("Scalar policy requires a scalar node.");

    internal static Node.Group InspectSequenceV3<T>(BclCollectionPolicies policies, IReadOnlyCollection<T> values, Segment segment, Type declaredType,
        Func<T,Segment,Node> inspect, ScalarBinding<T>? scalar, bool deferChildren)
    {
        var kind = policies.SequenceKind(values);
        var comparer = EffectiveValueComparer(policies.SequencePolicy(values), scalar?.UsesNativeScalarEquality == true);
        var policy = InspectionIdentity.Create(comparer);
        var explicitPolicy = scalar?.ExplicitScalarPolicy;
        if(deferChildren && kind==GroupKind.Sequence)
        {
            // Non-indexable sources are enumerated once, not retained as
            // a suspended iterator. The payload getters still remain lazy.
            var indexed=values as IReadOnlyList<T> ?? values.ToArray();
            if(scalar is not null)
            {
                var typed=new TypedScalarSequence<T>(indexed,scalar,comparer,policy);
                return Node.Group.DeferredScalars(segment,typed,declaredType,policy??explicitPolicy);
            }
            return Node.Group.DeferredSequence(segment,indexed.Count,
                i=>ApplyScalarPolicy(inspect(indexed[i],new Segment.Index(i)),policy),
                declaredType,policy??explicitPolicy,elementSlots:new ElementSlots<T>(i=>indexed[i]));
        }
        var children = ImmutableArray.CreateBuilder<Node>(values.Count);
        foreach (var value in values)
            children.Add(ApplyScalarPolicy(inspect(value, new Segment.Index(children.Count)), policy));
        return new(segment, kind,
            children.Count == children.Capacity ? children.MoveToImmutable() : children.ToImmutable(),
            valuePolicy: policy ?? explicitPolicy, declaredType: declaredType);
    }

    private static Node.Group InspectKeyedV3<T,K>(IEnumerable<T> values, Segment segment, Type declaredType,
        GroupKind kind, Func<T,K> key, Func<K,Segment.Key> identity, Func<T,Segment,Node> inspect,
        IInspectionEquality keyPolicy, IInspectionEquality? valuePolicy,
        bool deferChildren=false,Func<IReadOnlyList<T>,object>? createSlots=null) where K:notnull
    {
        if(deferChildren)
        {
            var payloads=new List<T>();
            var keys=ImmutableArray.CreateBuilder<Segment.Key>();
            foreach(var value in values)
            {
                keys.Add(identity(key(value)));
                payloads.Add(value);
            }
            var identities=keys.DrainToImmutable();
            return Node.Group.DeferredKeyed(segment,kind,identities,keyPolicy,
                i=>inspect(payloads[i],identities[i]),declaredType,valuePolicy,
                elementSlots:createSlots?.Invoke(payloads)??new ElementSlots<T>(i=>payloads[i]));
        }
        int capacity = values.TryGetNonEnumeratedCount(out int count) ? count : 0;
        var children = ImmutableArray.CreateBuilder<Node>(capacity);
        foreach (var value in values)
            children.Add(inspect(value, identity(key(value))));
        // Group validates unique identities and matching key policy.
        return new(segment, kind, children.Count == children.Capacity ? children.MoveToImmutable() : children.ToImmutable(),
            keyPolicy, valuePolicy, declaredType: declaredType);
    }

    private static Segment.Key KeyV3<K>(K key, ScalarMetadata metadata) where K:notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        return new(key, metadata);
    }

    internal static Node.Group InspectConfiguredKeyedSequenceV3<T,K>(BclCollectionPolicies policies, IEnumerable<T> values, Segment segment, Type declaredType,
        Func<T,K> key, IEqualityComparer<K> comparer, string? policyId, Func<T,Segment,Node> inspect,
        Func<object?,CultureInfo,string?>? standard, Func<object?,CultureInfo,string?>? formatter,
        IInspectionEquality? valuePolicy,bool deferChildren=false) where K:notnull
    {
        policies.RequireDefaultSequencePolicy(values);
        var policy = InspectionIdentity.CreateTyped(comparer, policyId);
        var metadata = new ScalarMetadata(policy, formatter, standard);
        return InspectKeyedV3(values, segment, declaredType, GroupKind.KeyedSequence, key,
            k => KeyV3(k, metadata), inspect, policy, valuePolicy,deferChildren);
    }

    internal static Node.Group InspectMapV3<K,V>(BclCollectionPolicies policies, IReadOnlyDictionary<K,V> map, Segment segment, Type declaredType,
        Func<V,Segment,Node> inspect, bool nativeScalar, IInspectionEquality? explicitPolicy,
        Func<object?,CultureInfo,string?>? standard, Func<object?,CultureInfo,string?>? formatter,
        bool deferChildren=false) where K:notnull
    {
        var (key, value, ordered) = policies.MapPolicy(map);
        var kp = InspectionIdentity.CreateTyped(key);
        var vp = InspectionIdentity.Create(EffectiveValueComparer(value, nativeScalar));
        var metadata = new ScalarMetadata(kp, formatter, standard);
        return InspectKeyedV3(map, segment, declaredType, ordered ? GroupKind.KeyedSequence : GroupKind.Map,
            x => x.Key, k => KeyV3(k, metadata),
            (x,s) => ApplyScalarPolicy(inspect(x.Value,s),vp), kp, explicitPolicy ?? vp,deferChildren,
            payloads=>new ElementSlots<V>(i=>payloads[i].Value));
    }

    internal static Node.Group InspectSetV3<T>(BclCollectionPolicies policies, IReadOnlySet<T> values, Segment segment, Type declaredType,
        Func<T,Segment,Node> inspect, IInspectionEquality? explicitPolicy,
        Func<object?,CultureInfo,string?>? standard, Func<object?,CultureInfo,string?>? formatter,
        bool deferChildren=false)
    {
        var comparer = policies.SetPolicy(values);
        var policy = InspectionIdentity.CreateTyped(comparer);
        var metadata = new ScalarMetadata(policy, formatter, standard);
        return InspectKeyedV3(values,segment,declaredType,GroupKind.Set,x=>new SetKey<T>(x),
            k=>new Segment.Key(k.Value,metadata),inspect,policy,explicitPolicy,deferChildren);
    }

    internal static Node.Group InspectFlagsV3<T>(ulong bits, Func<ulong,T> fromBits,
        Func<object?,CultureInfo,string?>? formatter, Segment segment) where T:struct,Enum
    {
        var children = ImmutableArray.CreateBuilder<Node>();
        var policy = InspectionEquality<T>.Default;
        var metadata = new ScalarMetadata(policy, null, formatter);
        while (bits != 0)
        {
            var value = fromBits(TakeLowestBit(ref bits));
            children.Add(new Node.Scalar(new Segment.Key(value,metadata),value,metadata));
        }
        return new(segment,GroupKind.Set,children.ToImmutable(),policy,declaredType:typeof(T));
    }

}
