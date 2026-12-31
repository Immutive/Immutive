using Microsoft.CodeAnalysis;
using Immutive.Purity;

// The targeting pack describes a signature, not a method body. Keep every
// observable constraint even when a different one is the primary review reason.
internal static class Declaration
{
    // A catalog entry for a property describes a read, never its setter.
    internal static string Scope(ISymbol member, FrameworkRule rule) => member switch
    {
        IFieldSymbol => "FieldRead",
        IPropertySymbol when rule != FrameworkRule.Unknown => "Getter",
        IPropertySymbol or IEventSymbol => "Accessors",
        _ => "Call"
    };

    internal static string Describe(ISymbol member, FrameworkRule rule)
    {
        var shape = new List<string>();
        var method = member as IMethodSymbol;
        var property = member as IPropertySymbol;
        var parameters = method?.Parameters ?? property?.Parameters ?? [];
        if (!member.IsStatic) shape.Add("Receiver");
        if (member.ContainingType.IsGenericType || method is { IsGenericMethod: true }) shape.Add("TypeArguments");
        if (member is IFieldSymbol field)
        {
            if (field is { IsConst: true, HasConstantValue: true })
                return "Literal\tConstant\tNone\tFixedRuntime\tNoKnownRisk\tNone\tConstant";
            return string.Join("\t", "Storage", field.IsStatic ? "StaticField" : "Receiver",
                "None", "Unknown", field.IsStatic ? "Initializer" : "Receiver", "ReadOnlyAccess",
                field.IsReadOnly ? "ReadonlyField" : "MutableField");
        }

        bool dispatch = member.IsAbstract || (member.IsVirtual || member.IsOverride) && !member.IsSealed &&
            !member.ContainingType.IsSealed;
        if (dispatch) shape.Add(member.IsAbstract ? "Abstract" : "Virtual");
        if (member is IEventSymbol) shape.Add("Subscription");
        if (property != null)
        {
            if (property.GetMethod?.DeclaredAccessibility == Accessibility.Public) shape.Add("Getter");
            if (property.SetMethod?.DeclaredAccessibility == Accessibility.Public) shape.Add("Setter");
        }
        if (method?.MethodKind == MethodKind.Constructor) shape.Add("Construction");
        if (method?.MethodKind == MethodKind.DelegateInvoke) shape.Add("DelegateInvoke");
        if (method?.MethodKind is MethodKind.UserDefinedOperator or MethodKind.Conversion) shape.Add("Operator");
        bool callback = parameters.Any(p => p.Type.TypeKind is TypeKind.Delegate or TypeKind.FunctionPointer);
        if (callback) shape.Add("CallbackParameter");
        bool location = parameters.Any(p => p.RefKind is RefKind.Out or RefKind.Ref);
        if (location) shape.Add("WritableReference");
        if (parameters.Any(p => p.RefKind is RefKind.In or RefKind.RefReadOnlyParameter)) shape.Add("InputReference");
        if ((method?.RefKind ?? property?.RefKind ?? RefKind.None) != RefKind.None) shape.Add("ReferenceReturn");
        if (parameters.Any(p => p.Type.TypeKind == TypeKind.Pointer)) shape.Add("Pointer");
        if (parameters.Any(p => p.Type.TypeKind == TypeKind.Interface)) shape.Add("InterfaceParameter");
        if (parameters.Any(p => p.Type is IArrayTypeSymbol)) shape.Add("ArrayParameter");
        if (member.IsExtern) shape.Add("ExternalBody");
        if (shape.Count == 0) shape.Add("Static");
        var requirements = string.Join("|", shape);
        if (rule != FrameworkRule.Unknown)
        {
            var effect = FrameworkEffects.Describe(member, rule);
            return string.Join("\t", "Catalog", effect.Read, effect.Write, effect.Determinism, effect.Exception,
                effect.Condition, requirements);
        }

        // These are reasons to inspect a body, never evidence of an actual write
        // or an invocation of a delegate. In particular 'out' can throw first.
        string reason = member is IEventSymbol ? "Event" :
            method?.MethodKind == MethodKind.DelegateInvoke ? "Delegate" :
            dispatch ? "Dispatch" : member.IsExtern ? "External" :
            callback ? "Callback" : location ? "Location" :
            property != null ? "Accessor" :
            method?.MethodKind == MethodKind.Constructor ? "Construction" : "Implementation";
        return string.Join("\t", reason, "Unknown", "Unknown", "Unknown", "Unknown", "InspectBody", requirements);
    }
}
