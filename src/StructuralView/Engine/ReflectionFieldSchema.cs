using System.Globalization;
using System.Reflection;
using Immutive.StructuralView.Engine.Generated;

namespace Immutive.StructuralView.Engine;

internal sealed partial class ReflectionPlanBuilder
{
    internal static class ObjectDefinition<T>
    {
        internal static readonly Lazy<FieldSchema<T>> Schema = new(() =>
        {
            var schema = ReflectionDescriptor.Get(typeof(T));
            if (schema.Shape != SchemaShape.Object || schema.Members.IsEmpty)
                throw new NotSupportedException($"Expected an object with inspectable members on {typeof(T)}.");

            return GeneratedSchema<T>.ReflectedObject([.. schema.Members.OrderBy(m => m.Id, StringComparer.Ordinal)
                .Select(m => new ReflectedMember<T>(m))]).AsFieldSchema();
        });
    }

    // Adapt only the outer members needed by Extend and Group. Nested types,
    // recursive edges, collections and scalar policies use the original plan.
    private sealed class ReflectedMember<T>(SchemaMember member) : GeneratedMember<T>
    {
        private readonly bool ignored = member.Member.IsDefined(typeof(global::Immutive.StructuralView.StructureIgnoreAttribute), false);
        private readonly Lazy<object> getter = new(() =>
            ReflectionPlanBuilder.Create(nameof(TypedGetter), [typeof(T), member.ValueType], member.Member));

        internal override GeneratedAddress Address =>
            new(typeof(T), member.Member.DeclaringType, member.Name, member.Member.MemberType);
        internal override object Getter => getter.Value;
        internal override string DefinitionName => member.Id;
        internal override bool IgnoredByDefault => ignored;
        internal override Func<object?, CultureInfo, string?>? KeyFormatter =>
            ReflectionPresentation.EnumFormatter(member.ValueType);

        internal override BoundGeneratedMember<T>? Bind(GeneratedPlanContext context)
        {
            if (context.Rule(member.ValueType, Address, OptionAxis.Inclusion,
                ignored ? MemberInclusion.Ignore : null) is MemberInclusion.Ignore) return null;
            if (string.IsNullOrWhiteSpace(member.Id))
                throw new InvalidOperationException($"Invalid member ID on {typeof(T)}.");

            var plan = context.Reflection.Build(member.ValueType, typeof(T), member.Member);
            return (BoundGeneratedMember<T>)ReflectionPlanBuilder.Create(nameof(BindField),
                [typeof(T), member.ValueType], member, plan, Getter);
        }
    }

    private static object TypedGetter<T, TValue>(MemberInfo member)
        => ReflectionAccessors.CreateTyped<T, TValue>(member);

    private static BoundGeneratedMember<T> BindField<T, TValue>(
        SchemaMember member, DeferredReflectionPlan plan, Func<T, TValue> getter)
    {
        var name = DescribeMember(member, typeof(T));
        var scalar = (plan.Target as ReflectionScalarPlan<TValue>)?.Scalar;
        return new(name, (value, state, segment) => plan.InspectNode(getter(value), state, segment),
            () => scalar, rows => new TypedColumn<T, TValue>(getter, scalar!, name, rows),
            getter, plan.DescribeCatalog, null);
    }
}
