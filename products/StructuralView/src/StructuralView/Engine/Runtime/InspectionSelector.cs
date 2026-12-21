using System.Linq.Expressions;
using System.Reflection;

namespace Immutive.StructuralView.Engine;

internal static class InspectionSelector
{
    internal static MemberInfo Resolve<T, TValue>(Expression<Func<T, TValue>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (selector.Body is not MemberExpression member ||
            member.Expression != selector.Parameters[0])
            throw new ArgumentException("A direct instance property or field selector is required.", nameof(selector));

        bool supported = member.Member switch
        {
            PropertyInfo p => p.GetMethod is { IsPublic: true, IsStatic: false } &&
                p.GetIndexParameters().Length == 0 && p.PropertyType == typeof(TValue),
            FieldInfo f => f.IsPublic && !f.IsStatic && f.FieldType == typeof(TValue),
            _ => false
        };
        if (!supported)
            throw new ArgumentException("The selector must identify a public readable instance member with its exact type.", nameof(selector));

        return member.Member;
    }
}
